using System.Diagnostics;
using System.Runtime.InteropServices;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Rasterizes convex volume bounds into sorted per-pixel intervals and a GPU descriptor table.</summary>
public sealed class ForgeVolumePass : IDisposable
{
    /// <summary>Maximum number of exposed intervals per pixel. The next layer detects overflow.</summary>
    public const int IntervalCapacity = ForgeVolumeShaderDeclarations.IntervalCapacity;
    /// <summary>Number of uint4 texels per GPU descriptor.</summary>
    public const int DescriptorWidth = 10;
    /// <summary>CPU time spent capturing, validating, culling and ordering the last recorded set.</summary>
    public TimeSpan LastPreparationTime { get; private set; }
    private readonly ForgeContext _context;
    private readonly ForgeMaterial _geometry;
    private readonly ForgeMaterial _table;
    private readonly ForgeMesh _quad;
    private ForgeRenderTarget[] _layers = [];
    private ForgeRenderTarget? _descriptors;
    private ForgeTexture? _opaqueDepth;
    private ForgeVolumeDepthEncoding _depthEncoding;
    private ForgeVolumeRayMapping? _rayMapping;
    private ForgeParameters? _instanceOwner;
    private bool _disposed;

    /// <summary>Creates the reusable Forge volume pass and compiles its internal Rune shaders.</summary>
    /// <param name="context">Owning context on the rendering thread.</param>
    /// <param name="compiler">Forge material compiler.</param>
    public ForgeVolumePass(ForgeContext context, ForgeMaterialCompiler compiler)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(compiler);
        _context = context;

        var allocated = new List<IDisposable>();
        try
        {
            _geometry = CreateEmbeddedMaterial(context, compiler, "Geometry", "Intervals");
            allocated.Add(_geometry);
            _table = CreateEmbeddedMaterial(context, compiler, "Descriptors", "Table");
            allocated.Add(_table);
            using var white = context.GetDefaultTexture("white");
            _geometry.SetTexture(white);
            _table.SetTexture(white);
            _quad = CreateMesh(context, [new(-1,-1,0), new(1,-1,0), new(1,1,0), new(-1,1,0)], [0,1,2,0,2,3]);
            allocated.Add(_quad);
        }
        catch
        {
            foreach (var resource in allocated) resource.Dispose();
            throw;
        }
    }

    /// <summary>Creates a material that visualizes the interval buffers over a supplied scene color.</summary>
    /// <param name="context">Owning context on the rendering thread.</param>
    /// <param name="compiler">Forge material compiler.</param>
    /// <returns>Caller-owned material. Call <see cref="Bind(ForgeMaterial)"/> and supply scene color before drawing a fullscreen mesh.</returns>
    public static ForgeMaterial CreateDebugMaterial(ForgeContext context, ForgeMaterialCompiler compiler)
        => CreateEmbeddedMaterial(context, compiler, "Debug", "Inspect");

    /// <summary>Creates a spatial reconstruction pass for an integrated optical buffer.</summary>
    /// <param name="context">Owning context on the rendering thread.</param>
    /// <param name="compiler">Forge material compiler.</param>
    /// <returns>Caller-owned reconstruction pass.</returns>
    public static ForgeVolumeReconstruction CreateReconstruction(ForgeContext context, ForgeMaterialCompiler compiler)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(compiler);
        return new(context, compiler);
    }

    /// <summary>Creates a persistent fixed-origin directional cache using this pass for spherical intervals.</summary>
    /// <param name="compiler">Forge material compiler.</param>
    /// <param name="resolution">Height of the 2:1 equal-area spherical map, independent of the window.</param>
    /// <param name="tileSize">Nominal tile size in texels, a power of two from 2 to resolution. Default is 16.</param>
    /// <param name="checkerboardSize">Sparse sampling block size, a power of two from 1 to tileSize.</param>
    /// <returns>Caller-owned cache. Keep this volume pass alive for cache captures.</returns>
    public ForgeDirectionalVolumeCache CreateDirectionalCache(ForgeMaterialCompiler compiler, uint resolution = 128, uint tileSize = 16,
        uint checkerboardSize = 1) =>
        CreateDirectionalCache(compiler, TimeProvider.System, resolution, tileSize, checkerboardSize);

    /// <summary>Creates a directional cache that measures elapsed time using the supplied clock.</summary>
    public ForgeDirectionalVolumeCache CreateDirectionalCache(ForgeMaterialCompiler compiler, TimeProvider clock,
        uint resolution = 128, uint tileSize = 16, uint checkerboardSize = 1)
    {
        Check();
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(clock);
        return new(this, _context, compiler, resolution, tileSize, checkerboardSize, clock);
    }

    internal ForgeTexture GetIntervalTexture(int layer)
    {
        CheckRecorded();
        return _layers[layer].GetColorTexture();
    }

    /// <summary>Records conservative intervals for enabled local-sphere volumes after the opaque pass.</summary>
    /// <param name="frame">Acquired frame with no active graphics pass.</param>
    /// <param name="opaqueScene">Same-frame target containing opaque depth.</param>
    /// <param name="view">Perspective camera that produced opaque depth.</param>
    /// <param name="volumes">Spatial instances with unique enabled IDs.</param>
    /// <param name="depthEncoding">Encoding used by the opaque pass.</param>
    /// <param name="maximumDistance">Optional positive finite world distance along the ray.</param>
    public void RecordVolumes(ForgeFrame frame, ForgeRenderTarget opaqueScene, ForgeView view,
        IReadOnlyList<ForgeVolume> volumes, ForgeVolumeDepthEncoding depthEncoding = ForgeVolumeDepthEncoding.Perspective,
        float? maximumDistance = null, ForgeVolumeRayMapping? rayMapping = null)
    {
        ArgumentNullException.ThrowIfNull(volumes);
        if (maximumDistance is { } limit && (!float.IsFinite(limit) || limit <= 0))
            throw new ArgumentOutOfRangeException(nameof(maximumDistance));
        var started = Stopwatch.GetTimestamp();
        var snapshot = new List<ForgeVolumeDescriptor>(volumes.Count);
        ForgeParameters? owner = null;
        foreach (var volume in volumes)
        {
            if (volume is null) throw new ArgumentException("A volume is null.", nameof(volumes));
            if (!volume.Enabled) continue;
            var bounds = volume.Bounds;
            var extents = new FVector3(bounds.Radius, bounds.Radius, bounds.Radius);
            if (volume.OwnerParameters is { } volumeOwner)
            {
                if (owner != null && !ReferenceEquals(owner, volumeOwner))
                    throw new ArgumentException("Volume instances must belong to the same Rune pipeline.", nameof(volumes));
                owner = volumeOwner;
            }
            var medium = volume.Medium;
            snapshot.Add(new ForgeVolumeDescriptor(volume.Id, volume.Transform, extents, ForgeVolumeShape.Ellipsoid,
                medium.ImplementationId, medium.InstanceIndex) { Sphere = bounds });
        }
        RecordCore(frame, opaqueScene, view, snapshot, depthEncoding, maximumDistance ?? float.MaxValue, started, rayMapping);
        _instanceOwner = owner;
    }

    /// <summary>Queues the legacy box and ellipsoid pass after the opaque scene pass.</summary>
    /// <param name="frame">Acquired frame with no active graphics pass.</param>
    /// <param name="opaqueScene">Same-frame target containing stored opaque depth. The volume pass only samples it.</param>
    /// <param name="view">Camera that produced opaque depth.</param>
    /// <param name="volumes">Frame snapshot of volumes with unique nonzero IDs.</param>
    /// <param name="depthEncoding">Encoding used by the opaque pass.</param>
    public void Record(ForgeFrame frame, ForgeRenderTarget opaqueScene, ForgeView view,
        IReadOnlyList<ForgeVolumeDescriptor> volumes, ForgeVolumeDepthEncoding depthEncoding = ForgeVolumeDepthEncoding.Perspective) =>
        RecordCore(frame, opaqueScene, view, volumes, depthEncoding, float.MaxValue, Stopwatch.GetTimestamp());

    private void RecordCore(ForgeFrame frame, ForgeRenderTarget opaqueScene, ForgeView view,
        IReadOnlyList<ForgeVolumeDescriptor> volumes, ForgeVolumeDepthEncoding depthEncoding, float maximumDistance, long started, ForgeVolumeRayMapping? rayMapping = null)
    {
        Check();
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(opaqueScene);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(volumes);
        frame.CheckUsable();
        frame.CheckCompatible(opaqueScene);
        if (!ReferenceEquals(frame.Context, _context)) throw new ArgumentException("Frame belongs to another Forge context.", nameof(frame));
        if (opaqueScene.Options.DepthFormat == ForgeRenderTargetDepthFormat.None)
            throw new ArgumentException("The opaque scene must provide a depth attachment.", nameof(opaqueScene));
        if (!Enum.IsDefined(depthEncoding)) throw new ArgumentOutOfRangeException(nameof(depthEncoding));
        var width = opaqueScene.Options.Width;
        var height = opaqueScene.Options.Height;
        var projection = view.GetProjection(width, height);
        ValidateAffine(view.View);

        var records = Prepare(volumes, view, projection, width, height, rayMapping.HasValue);
        ForgeVolumeRayMapping.Bind(_geometry.Parameters, rayMapping);
        var drawOrder = records.Where(record => record.ClipRectangle.HasValue).OrderByDescending(record => record.Data.VolumeId).ToArray();
        LastPreparationTime = Stopwatch.GetElapsedTime(started);
        _opaqueDepth?.Dispose();
        _opaqueDepth = null;
        EnsureTargets(opaqueScene.Options.Width, opaqueScene.Options.Height, (uint)records.Count);
        using var opaqueDepth = opaqueScene.GetDepthTexture();
        _geometry.SetDepthTexture(opaqueDepth);
        _geometry.SetUInt(ForgeVolumeShaderDeclarations.DepthEncodingProperty, (uint)depthEncoding);
        _geometry.SetFloat("FarPlane", view.FarPlane);
        _geometry.SetFloat("NearPlane", view.NearPlane);
        _geometry.SetFloat("MaximumDistance", maximumDistance);

        frame.SetView(view with { ClearColor = default });
        frame.BeginPass(_descriptors);
        frame.LabelGpuPass("Volume descriptors");
        _table.SetBool("MetadataRow", false);
        foreach (var record in records)
        {
            _table.SetMatrix("LocalToWorld", record.Data.LocalToWorld);
            _table.SetMatrix("WorldToLocal", record.WorldToLocal);
            _table.SetVector("BoundsData", record.Data.Sphere?.Center ?? record.Data.HalfExtents);
            _table.SetFloat("BoundsRadius", record.Data.Sphere?.Radius ?? 0);
            SetIdentity(_table, record);
            _table.SetUInt("MediumType", record.Data.MediumType);
            _table.SetUInt("MediumParametersIndex", record.Data.MediumParametersIndex);
            frame.Draw(_quad, _table);
        }
        _table.SetBool("MetadataRow", true);
        _table.SetUInt("VolumeIndex", _descriptors!.Options.Height - 1);
        _table.SetUInt("DescriptorCount", (uint)records.Count);
        frame.Draw(_quad, _table);
        frame.EndPass();

        var layerOptions = new ForgeRenderPassOptions { DepthStore = ForgeAttachmentStoreOperation.DontCare };
        for (var layer = 0; layer < _layers.Length; layer++)
        {
            // The unsigned texture slot requires a valid binding even when the first layer ignores it.
            using var previous = (layer == 0 ? _descriptors! : _layers[layer - 1]).GetColorTexture();
            _geometry.SetTexture("PreviousIntervals", previous);
            _geometry.SetBool("ReadPrevious", layer != 0);

            frame.BeginPass(_layers[layer], layerOptions);
            frame.LabelGpuPass(layer == IntervalCapacity ? "Volume overflow" : $"Volume intervals {layer + 1}");
            if (layer < drawOrder.Length)
            {
                foreach (var record in drawOrder)
                {
                    _geometry.SetMatrix("ViewToBounds", record.ViewToBounds);
                    _geometry.SetBool("ClipNearPlane", record.Data.Sphere.HasValue);
                    SetIdentity(_geometry, record);
                    _geometry.SetVector("ClipRectangle", record.ClipRectangle.GetValueOrDefault());
                    frame.Draw(_quad, _geometry);
                }
            }
            frame.EndPass();
        }

        _opaqueDepth = opaqueDepth.Retain();
        _depthEncoding = depthEncoding;
        _rayMapping = rayMapping;
        _instanceOwner = null;
        frame.SetView(view);
    }

    /// <summary>Binds interval and descriptor textures to Rune properties. The consumer must bind opaque depth separately.</summary>
    /// <param name="parameters">Parameters of a graphics material, Rune render pipeline or compute program.</param>
    public void Bind(ForgeParameters parameters)
    {
        CheckRecorded();
        ArgumentNullException.ThrowIfNull(parameters);
        if (_instanceOwner != null && !ReferenceEquals(parameters, _instanceOwner))
            throw new ArgumentException("Bind volume instances to their owning Rune pipeline parameters.", nameof(parameters));
        parameters.SetUInt(ForgeVolumeShaderDeclarations.DepthEncodingProperty, (uint)_depthEncoding);
        ForgeVolumeRayMapping.Bind(parameters, _rayMapping);
        for (var layer = 0; layer < _layers.Length; layer++)
        {
            using var texture = _layers[layer].GetColorTexture();
            parameters.SetTexture(ForgeVolumeShaderDeclarations.IntervalProperty(layer), texture);
        }
        using var descriptorTexture = _descriptors!.GetColorTexture();
        parameters.SetTexture(ForgeVolumeShaderDeclarations.DescriptorProperty, descriptorTexture);
    }

    /// <summary>Binds intervals, descriptors and opaque depth to a consuming fullscreen material.</summary>
    /// <param name="material">Rune material declaring the volume properties and depth input.</param>
    public void Bind(ForgeMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        Bind(material.Parameters);
        material.SetDepthTexture(_opaqueDepth!);
    }

    /// <summary>Synchronously reads a completed interval layer as interleaved entry bits, exit bits, ID and descriptor index.</summary>
    /// <param name="layer">Zero-based layer. Index <see cref="IntervalCapacity"/> returns the overflow witness.</param>
    /// <returns>RGBA32Uint texels in target order. Zero ID denotes no interval.</returns>
    public uint[] ReadIntervalLayer(int layer)
    {
        CheckRecorded();
        if ((uint)layer >= (uint)_layers.Length) throw new ArgumentOutOfRangeException(nameof(layer));
        return _layers[layer].ReadColorUint32();
    }

    /// <summary>Synchronously reads the completed RGBA32Uint descriptor table for diagnostics.</summary>
    /// <returns>Ten RGBA32Uint texels per row, including unused zero rows.</returns>
    public uint[] ReadDescriptorTable()
    {
        CheckRecorded();
        var data = _descriptors!.ReadColorUint32();
        return data[..^(DescriptorWidth * 4)];
    }

    private void EnsureTargets(uint width, uint height, uint count)
    {
        if (_layers.Length == 0 || _layers[0].Options.Width != width || _layers[0].Options.Height != height)
        {
            var next = new List<ForgeRenderTarget>(IntervalCapacity + 1);
            try
            {
                for (var i = 0; i <= IntervalCapacity; i++)
                    next.Add(_context.CreateRenderTarget(new(width, height)
                    {
                        ColorFormat = ForgeRenderTargetColorFormat.Rgba32Uint,
                        DepthFormat = ForgeRenderTargetDepthFormat.Depth32Float
                    }));
            }
            catch
            {
                foreach (var target in next) target.Dispose();
                throw;
            }
            foreach (var target in _layers) target.Dispose();
            _layers = next.ToArray();
        }

        if (_descriptors is null || _descriptors.Options.Height <= count)
        {
            var table = _context.CreateRenderTarget(new(DescriptorWidth, checked(Math.Max(1u, count) + 1))
            {
                ColorFormat = ForgeRenderTargetColorFormat.Rgba32Uint,
                DepthFormat = ForgeRenderTargetDepthFormat.None
            });
            _descriptors?.Dispose();
            _descriptors = table;
        }
    }

    private static List<Capture> Prepare(IReadOnlyList<ForgeVolumeDescriptor> volumes, ForgeView view,
        FMatrix4x4 projection, uint width, uint height, bool spherical)
    {
        var ids = new HashSet<uint>();
        var records = new List<Capture>(volumes.Count);
        for (var i = 0; i < volumes.Count; i++)
        {
            var volume = volumes[i] ?? throw new ArgumentException("A volume descriptor is null.", nameof(volumes));
            if (volume.VolumeId == 0 || !ids.Add(volume.VolumeId))
                throw new ArgumentException("Volume IDs must be unique and nonzero.", nameof(volumes));
            if (!Enum.IsDefined(volume.Shape)) throw new ArgumentOutOfRangeException(nameof(volumes), "Unknown volume shape.");
            var extents = volume.HalfExtents;
            if (!(extents.X > 0 && extents.Y > 0 && extents.Z > 0 &&
                  float.IsFinite(extents.X) && float.IsFinite(extents.Y) && float.IsFinite(extents.Z)))
                throw new ArgumentException("Volume half-extents must be finite and positive.", nameof(volumes));
            ValidateAffine(volume.LocalToWorld);
            var localToWorld = Widen(volume.LocalToWorld);
            var inverse = Narrow(localToWorld.Inverse);
            var center = volume.Sphere?.Center ?? default;
            var unitToLocal = new DMatrix4x4(extents.X,0,0,center.X, 0,extents.Y,0,center.Y, 0,0,extents.Z,center.Z, 0,0,0,1);
            // Compose the camera and local origin in double before narrowing the camera-relative matrices.
            var boundsToView = Widen(view.View) * localToWorld * unitToLocal;
            var viewToBounds = Narrow(boundsToView.Inverse);
            if (!IsFinite(inverse) || !IsFinite(Narrow(boundsToView)) || !IsFinite(viewToBounds))
                throw new ArgumentException("Volume bounds or their inverse are outside the finite rendering range.", nameof(volumes));

            var rectangle = spherical ? new FVector4(-1,-1,1,1) : ProjectBounds(boundsToView, view, projection, width, height, volume.Sphere.HasValue);
            records.Add(new(volume, inverse, viewToBounds, (uint)records.Count, rectangle));
        }
        return records;
    }

    private static FVector4? ProjectBounds(DMatrix4x4 boundsToView, ForgeView view, FMatrix4x4 projection,
        uint width, uint height, bool clipNear)
    {
        var radius = Math.Abs(boundsToView.M20) + Math.Abs(boundsToView.M21) + Math.Abs(boundsToView.M22);
        var nearestZ = boundsToView.M23 + radius;
        var farthestZ = boundsToView.M23 - radius;
        if (farthestZ >= (clipNear ? -view.NearPlane : 0) || nearestZ < -view.FarPlane) return null;
        if (nearestZ >= -view.NearPlane)
        {
            // Perspective division is unsafe on a box crossing the eye. Test the side planes before
            // falling back to fullscreen so a near, entirely off-axis bound does not consume any draws.
            if (!OverlapsPlane(projection.M00, 0) || !OverlapsPlane(-projection.M00, 0) ||
                !OverlapsPlane(0, projection.M11) || !OverlapsPlane(0, -projection.M11)) return null;
            return new(-1,-1,1,1);
        }

        bool OverlapsPlane(double x, double y)
        {
            var center = x*boundsToView.M03 + y*boundsToView.M13 - boundsToView.M23;
            var extent = Math.Abs(x*boundsToView.M00 + y*boundsToView.M10 - boundsToView.M20)
                + Math.Abs(x*boundsToView.M01 + y*boundsToView.M11 - boundsToView.M21)
                + Math.Abs(x*boundsToView.M02 + y*boundsToView.M12 - boundsToView.M22);
            var margin = 1e-6 * (Math.Abs(x*boundsToView.M03) + Math.Abs(y*boundsToView.M13)
                + Math.Abs(boundsToView.M23) + extent);
            return center + extent >= -margin;
        }

        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        for (var corner = 0; corner < 8; corner++)
        {
            var point = boundsToView * new DVector4((corner & 1) == 0 ? -1 : 1,
                (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1, 1);
            var x = projection.M00 * point.X / -point.Z;
            var y = projection.M11 * point.Y / -point.Z;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }
        // Padding keeps subpixel projections rasterizable; only the analytic test can emit an interval.
        var left = Math.Max(-1, minX - 2.0 / width);
        var top = Math.Max(-1, minY - 2.0 / height);
        var right = Math.Min(1, maxX + 2.0 / width);
        var bottom = Math.Min(1, maxY + 2.0 / height);
        return left < right && top < bottom ? new((float)left, (float)top, (float)right, (float)bottom) : null;
    }

    private static void ValidateAffine(FMatrix4x4 matrix)
    {
        var determinant = Widen(matrix).Determinant;
        if (!IsFinite(matrix) || matrix.M30 != 0 || matrix.M31 != 0 || matrix.M32 != 0 || matrix.M33 != 1 ||
            determinant == 0 || !double.IsFinite(determinant))
            throw new ArgumentException("The camera and volume transforms must be finite, invertible affine matrices.");
    }

    private static bool IsFinite(FMatrix4x4 value)
    {
        foreach (var element in MemoryMarshal.Cast<FMatrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref value, 1)))
            if (!float.IsFinite(element)) return false;
        return true;
    }

    private static DMatrix4x4 Widen(FMatrix4x4 m) => new(m.M00,m.M01,m.M02,m.M03, m.M10,m.M11,m.M12,m.M13,
        m.M20,m.M21,m.M22,m.M23, m.M30,m.M31,m.M32,m.M33);

    private static FMatrix4x4 Narrow(DMatrix4x4 m) => new((float)m.M00,(float)m.M01,(float)m.M02,(float)m.M03,
        (float)m.M10,(float)m.M11,(float)m.M12,(float)m.M13, (float)m.M20,(float)m.M21,(float)m.M22,(float)m.M23,
        (float)m.M30,(float)m.M31,(float)m.M32,(float)m.M33);

    private static void SetIdentity(ForgeMaterial material, Capture record)
    {
        material.SetUInt("VolumeShape", (uint)record.Data.Shape);
        material.SetUInt("VolumeId", record.Data.VolumeId);
        material.SetUInt("VolumeIndex", record.Index);
    }

    internal static ForgeMaterial CreateEmbeddedMaterial(ForgeContext context, ForgeMaterialCompiler compiler, string name, string pass)
    {
        var resource = $"Igdrasil.Forge.Volumes.{name}.rune";
        using var stream = typeof(ForgeVolumePass).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing embedded shader '{resource}'.");
        using var reader = new StreamReader(stream);
        return context.CreateMaterial(RuneShaderDefinition.Parse(reader.ReadToEnd(), resource), compiler, pass);
    }

    private static ForgeMesh CreateMesh(ForgeContext context, FVector3[] positions, uint[] indices)
        => context.CreateMesh(positions.Select(position => new ForgeVertex(position, default, default)).ToArray(), indices);

    private void Check()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _context.CheckUsable();
    }

    private void CheckRecorded()
    {
        Check();
        if (_opaqueDepth is null) throw new InvalidOperationException("Record volume intervals before consuming them.");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _context.CheckThread();
        _disposed = true;
        _opaqueDepth?.Dispose();
        _geometry.Dispose();
        _table.Dispose();
        _quad.Dispose();
        _descriptors?.Dispose();
        foreach (var target in _layers) target.Dispose();
    }

    private sealed record Capture(ForgeVolumeDescriptor Data, FMatrix4x4 WorldToLocal, FMatrix4x4 ViewToBounds,
        uint Index, FVector4? ClipRectangle);
}
