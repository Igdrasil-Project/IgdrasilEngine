namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Reconstructs an optical image and composites it over an opaque scene.</summary>
public sealed class ForgeVolumeReconstruction : IDisposable
{
    private readonly ForgeMaterial _material;
    private readonly ForgeMesh _fullscreen;

    internal ForgeVolumeReconstruction(ForgeContext context, ForgeMaterialCompiler compiler)
    {
        _material = ForgeVolumePass.CreateEmbeddedMaterial(context, compiler, "Reconstruct", "Reconstruct");
        try
        {
            _fullscreen = context.CreateMesh([
                new ForgeVertex(new(-1, -1, 0), new(0, 0), default),
                new ForgeVertex(new(3, -1, 0), new(2, 0), default),
                new ForgeVertex(new(-1, 3, 0), new(0, 2), default)], [0u, 1u, 2u]);
        }
        catch
        {
            _material.Dispose();
            throw;
        }
    }

    /// <summary>Filter applied to the optical buffers before composition.</summary>
    public ForgeVolumeSpatialFilter Filter { get; set; } = ForgeVolumeSpatialFilter.DepthAware;

    /// <summary>Encoding shared by the opaque depth and the optical buffer's reference depth.</summary>
    public ForgeVolumeDepthEncoding DepthEncoding { get; set; }

    /// <summary>Falloff of the bilateral weight as relative view-space depth changes.</summary>
    public float DepthSensitivity { get; set; } = 64;

    /// <summary>0 shows the composite. 1–5 show radiance, transmittance, depth, weight and rejected pixels.</summary>
    public uint DebugMode { get; set; }

    /// <summary>Records a fullscreen optical composite, leaving the opaque inputs available for later passes.</summary>
    /// <param name="frame">Acquired frame with no active graphics pass.</param>
    /// <param name="scene">Full-resolution opaque color and depth.</param>
    /// <param name="view">Camera that produced the opaque scene.</param>
    /// <param name="radiance">Integrated linear HDR RGB radiance, in optical-buffer resolution.</param>
    /// <param name="transmittance">Integrated RGB transmittance at the same resolution as <paramref name="radiance"/>.</param>
    /// <param name="referenceDepth">Opaque depth used to integrate those samples, stored in the red channel.</param>
    /// <param name="output">Separate output matching the scene size, or null for the window.</param>
    public void Record(ForgeFrame frame, ForgeRenderTarget scene, ForgeView view, ForgeTexture radiance,
        ForgeTexture transmittance, ForgeTexture referenceDepth, ForgeRenderTarget? output = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(view);
        if (!Enum.IsDefined(Filter)) throw new ArgumentOutOfRangeException(nameof(Filter));
        if (!Enum.IsDefined(DepthEncoding)) throw new ArgumentOutOfRangeException(nameof(DepthEncoding));
        if (!float.IsFinite(DepthSensitivity) || DepthSensitivity < 0)
            throw new ArgumentOutOfRangeException(nameof(DepthSensitivity));
        if (ReferenceEquals(scene, output)) throw new ArgumentException("Reconstruction samples the opaque scene.", nameof(output));
        var size = output is null ? frame.Size : (output.Options.Width, output.Options.Height);
        if (size != (scene.Options.Width, scene.Options.Height))
            throw new ArgumentException("Scene and reconstruction output must have the same size.", nameof(output));

        using var color = scene.GetColorTexture();
        using var depth = scene.GetDepthTexture();
        _material.SetTexture(color);
        _material.SetDepthTexture(depth);
        _material.SetTexture("VolumeRadiance", radiance);
        _material.SetTexture("VolumeTransmittance", transmittance);
        _material.SetTexture("VolumeReferenceDepth", referenceDepth);
        _material.SetUInt("VolumeDepthEncoding", (uint)DepthEncoding);
        _material.SetUInt("SpatialFilter", (uint)Filter);
        _material.SetFloat("DepthSensitivity", DepthSensitivity);
        _material.SetUInt("DebugMode", DebugMode);

        frame.SetView(view);
        frame.BeginPass(output);
        frame.LabelGpuPass("Volume reconstruction");
        try { frame.Draw(_fullscreen, _material); }
        finally { frame.EndPass(); }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _fullscreen.Dispose();
        _material.Dispose();
    }
}
