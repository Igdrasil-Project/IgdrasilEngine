using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Persistent optical cache for an equal-area spherical map, with optional rolling temporal history.</summary>
public sealed class ForgeDirectionalVolumeCache : IDisposable
{
    private static readonly FVector3[] Forward =
        [new(1,0,0), new(-1,0,0), new(0,1,0), new(0,-1,0), new(0,0,1), new(0,0,-1)];
    private static readonly FVector3[] Right =
        [new(0,0,1), new(0,0,-1), new(-1,0,0), new(-1,0,0), new(-1,0,0), new(1,0,0)];
    private static readonly FVector3[] Up =
        [new(0,1,0), new(0,1,0), new(0,0,-1), new(0,0,1), new(0,1,0), new(0,1,0)];

    private readonly ForgeVolumePass _volumes;
    private readonly ForgeContext _context;
    private uint _tilesX, _tilesY;
    private uint[] _phases = [];
    private bool[] _queued = [];
    private uint[] _missing = [];
    private int[] _selectionRanks = [];
    private int _recordedRegions;
    private uint? _framePhase;
    private uint _recordStride;
    private readonly List<PendingPhase> _pending = [];
    private readonly List<UpdateCandidate> _candidates = [];
    private float[] _phaseTimes = [];
    private uint[] _phaseOrigins = [];
    private uint _originRevision;
    private readonly TimeProvider _clock;
    private readonly long _created;
    private readonly List<CaptureRegion> _work = [];
    private bool _initialized;
    private bool _clearedInCapture;
    private readonly ForgeRenderTarget _atlas;
    private ForgeRenderTarget? _captureScene;
    private ForgeRenderTarget? _historyScratch;
    private readonly ForgeMaterial _historyCopy;
    private bool _originMoved;
    private bool _temporalHistory;
    private ForgeVolumeDepthEncoding _captureDepthEncoding;
    private readonly Dictionary<string, ForgeRenderTarget> _captureBindings;
    private readonly ForgeMaterial _store;
    private readonly ForgeMaterial _composite;
    private readonly ForgeMaterial _coreDepth;
    private readonly ForgeMesh _quad;
    private ForgeFrame? _capture;
    private ForgeRenderPipeline? _integrator;
    private FVector3 _origin;
    private ulong _revision;
    private float _near;
    private float _far;

    /// <summary>Logical optical generation. Temporal history retains previous generations until their samples are refreshed.</summary>
    public uint Generation { get; private set; }

    /// <summary>Preserves compatible optical history across rolling origins and revisions, replacing each checkerboard sample when its phase is revisited.</summary>
    public bool TemporalHistoryEnabled { get; set; }

    /// <summary>Maximum display transition duration in real seconds, capped by the sample revisit interval and shortened by ray-origin motion. Updated samples replace the previous cycle without multi-cycle averaging.</summary>
    public float TemporalWindowSeconds { get; set; } = .25f;

    /// <summary>Depth encoding of the private capture scene. Reciprocal depth supports a wide range of normalized volume distances.</summary>
    public ForgeVolumeDepthEncoding CaptureDepthEncoding { get; set; }

    /// <summary>Optional inverse transform of an opaque unit sphere. Its surface clips captures and matches scene depth at composition. Advance the scene revision when this boundary changes.</summary>
    public FMatrix4x4? OpaqueWorldToUnitSphere { get; set; }
    /// <summary>Optional conservative optical support ellipsoid. Rays outside it retain Scene Color without sampling or invalidating history.</summary>
    public FMatrix4x4? OpticalWorldToUnitSphere { get; set; }

    /// <summary>Controls how old samples contribute to reconstruction while waiting for an update.</summary>
    public ForgeVolumeCacheExpirationPolicy ExpirationPolicy { get; set; }

    /// <summary>Nearest or interpolated angular reconstruction. Optical interval compatibility is checked for every mode.</summary>
    public ForgeVolumeSpatialFilter Filter { get; set; } = ForgeVolumeSpatialFilter.DepthAware;

    /// <summary>Age in real seconds at which a sample becomes eligible for a refresh.</summary>
    public float SoftExpirationSeconds { get; set; } = float.PositiveInfinity;

    /// <summary>Age in real seconds giving a refresh higher priority and limiting use under hard and adaptive policies.</summary>
    public float HardExpirationSeconds { get; set; } = float.PositiveInfinity;

    /// <summary>Maximum tile phases scheduled per frame. Zero suspends updates.</summary>
    public int MaxTilesPerFrame { get; set; } = int.MaxValue;

    /// <summary>Maximum rectangular captures per frame, independently of their tile count. Each capture records its own interval, integration and store passes. Zero suspends captures.</summary>
    public int MaxCaptureRegionsPerFrame { get; set; } = int.MaxValue;

    /// <summary>Use one checkerboard phase for every capture in a frame. Pending tiles of that phase retain priority before advancing to another pattern.</summary>
    public bool SynchronizeCheckerboard { get; set; }

    /// <summary>Rectangular captures recorded by the latest Record call.</summary>
    public int LastCaptureRegionCount { get; private set; }

    /// <summary>Tile phases scheduled by the latest Record call that had no sample in the current generation.</summary>
    public int LastMissingTileUpdates { get; private set; }

    /// <summary>Tile phases scheduled by the latest Record call to refresh old samples.</summary>
    public int LastStaleTileUpdates { get; private set; }

    /// <summary>Height of the 2:1 equal-area map, in directional samples.</summary>
    public uint Resolution { get; }
    public uint Width => 2 * Resolution;
    public uint Height => Resolution;

    /// <summary>Number of directional samples recorded by the latest update. Cache hits report zero.</summary>
    public ulong LastIntegratedRayCount { get; private set; }

    /// <summary>Nominal width and height of a tile. Partial edge tiles are supported.</summary>
    public uint TileSize { get; private set; }

    /// <summary>Number of tiles selected by the latest conservative frustum test, including the filter border.</summary>
    public int LastVisibleTileCount { get; private set; }

    /// <summary>Number of new tiles integrated by the latest record call.</summary>
    public int LastUpdatedTileCount { get; private set; }

    /// <summary>Edge length of the per-frame checkerboard lattice. One integrates all missing samples.</summary>
    public uint CheckerboardSize { get; private set; }

    /// <summary>Changes scheduling without reallocating or clearing the optical atlas.
    /// Call between completed frames. All phases become eligible for refresh.</summary>
    public void ConfigureSampling(uint tileSize, uint checkerboardSize)
    {
        _context.CheckThread();
        if (TileSize == tileSize && CheckerboardSize == checkerboardSize) return;
        if (_capture is { } previous)
        {
            if (!previous.IsDisposed) throw new InvalidOperationException("Finish the current frame before changing sampling.");
            // Old scheduler state is discarded below; preserve atlas initialization semantics.
            if (!previous.WasPresented && _clearedInCapture) _initialized = false;
        }
        ResetLayout(tileSize, checkerboardSize);
        _capture = null;
        _pending.Clear();
        _work.Clear();
        _candidates.Clear();
        _framePhase = null;
        _recordedRegions = 0;
        _clearedInCapture = false;
        _composite.SetUInt("CheckerboardSize", checkerboardSize);
    }

    private void ResetLayout(uint tileSize, uint checkerboardSize)
    {
        if (tileSize < 2 || tileSize > Resolution || (tileSize & (tileSize - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(tileSize));
        if (checkerboardSize == 0 || checkerboardSize > tileSize || (checkerboardSize & (checkerboardSize - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(checkerboardSize));
        uint tilesX = Width / tileSize, tilesY = Height / tileSize;
        int count = checked((int)(tilesX * tilesY));
        int phaseCount = checked((int)((ulong)count * checkerboardSize * checkerboardSize));
        var phases = new uint[count];
        var queued = new bool[count];
        var missing = new uint[count];
        var ranks = new int[count];
        var times = new float[phaseCount];
        var origins = new uint[phaseCount];
        TileSize = tileSize;
        CheckerboardSize = checkerboardSize;
        _tilesX = tilesX; _tilesY = tilesY;
        _phases = phases; _queued = queued; _missing = missing;
        _selectionRanks = ranks; _phaseTimes = times; _phaseOrigins = origins;
    }

    private uint PhaseCount => CheckerboardSize * CheckerboardSize;
    private float ElapsedSeconds => (float)_clock.GetElapsedTime(_created).TotalSeconds;
    private const uint LastPackedGeneration = (1u << 22) - 1;

    private readonly record struct PendingPhase(int Tile, uint Phase, uint PreviousFilled, float PreviousTime, uint PreviousOriginRevision);
    private readonly record struct UpdateCandidate(int Tile, uint Phase, byte Priority, float Age);

    private readonly record struct CaptureRegion(uint Face, uint X, uint Y, uint Width, uint Height, uint Phase, int Rank);

    internal ForgeDirectionalVolumeCache(ForgeVolumePass volumes, ForgeContext context,
        ForgeMaterialCompiler compiler, uint resolution, uint tileSize, uint checkerboardSize, TimeProvider clock)
    {
        if (resolution is < 2 or > 8192 || (resolution & (resolution - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(resolution));
        _clock = clock;
        _created = _clock.GetTimestamp();
        Resolution = resolution;
        ResetLayout(tileSize, checkerboardSize);
        _volumes = volumes;
        _context = context;
        _captureBindings = new(StringComparer.Ordinal);
        var allocated = new List<IDisposable>();
        try
        {
            _atlas = context.CreateRenderTarget(new(Width, Height)
            {
                ColorFormats = [ForgeRenderTargetColorFormat.Rgba16Float, ForgeRenderTargetColorFormat.Rgba16Float,
                    ForgeRenderTargetColorFormat.Rgba32Float, ForgeRenderTargetColorFormat.Rgba32Float,
                    ForgeRenderTargetColorFormat.Rgba16Float, ForgeRenderTargetColorFormat.Rgba16Float],
                ColorNames = ["Radiance", "Transmittance", "Bounds", "OriginWeight", "StartRadiance", "StartTransmittance"],
                DepthFormat = ForgeRenderTargetDepthFormat.None
            });
            allocated.Add(_atlas);
            _store = ForgeVolumePass.CreateEmbeddedMaterial(context, compiler, "CacheFace", "Store");
            allocated.Add(_store);
            _historyCopy = ForgeVolumePass.CreateEmbeddedMaterial(context, compiler, "CacheHistory", "Copy");
            allocated.Add(_historyCopy);
            _composite = ForgeVolumePass.CreateEmbeddedMaterial(context, compiler, "DirectionalComposite", "Composite");
            allocated.Add(_composite);
            _coreDepth = ForgeVolumePass.CreateEmbeddedMaterial(context, compiler, "CacheCoreDepth", "Depth");
            allocated.Add(_coreDepth);
            _quad = context.CreateMesh([
                new ForgeVertex(new(-1,-1,0),new(0,0),default), new ForgeVertex(new(1,-1,0),new(1,0),default),
                new ForgeVertex(new(1,1,0),new(1,1),default), new ForgeVertex(new(-1,1,0),new(0,1),default)],
                [0u,1u,2u,0u,2u,3u]);
            allocated.Add(_quad);
            _store.SetUInt("Resolution", resolution);
            _composite.SetUInt("Resolution", resolution);
            _store.SetUInt("CheckerboardSize", checkerboardSize);
            _composite.SetUInt("CheckerboardSize", checkerboardSize);
        }
        catch
        {
            foreach (var resource in allocated) resource.Dispose();
            throw;
        }
    }

    /// <summary>Updates uncached tiles intersecting the camera frustum, including filtering support.</summary>
    /// <param name="frame">Acquired frame with no active graphics pass.</param>
    /// <param name="origin">Fixed ray origin in the same rendering coordinates as the volumes.</param>
    /// <param name="revision">Caller-managed version of the volumes, optical and lighting parameters, and simulation state.</param>
    /// <param name="integrator">Volume pipeline with an external HDR Scene and Integrated/Radiance and Integrated/Transmittance outputs.</param>
    /// <param name="volumes">Enabled spatial volumes and their linked media.</param>
    /// <param name="captureSettings">Camera pose, projection, clipping planes and optional shader time.</param>
    /// <param name="viewport">Dimensions of the opaque scene, or null to use the acquired window dimensions.</param>
    /// <returns>True when at least one tile was integrated.</returns>
    public bool Record(ForgeFrame frame, FVector3 origin, ulong revision, ForgeRenderPipeline integrator,
        IReadOnlyList<ForgeVolume> volumes, ForgeView captureSettings, (uint Width, uint Height)? viewport = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(integrator);
        ArgumentNullException.ThrowIfNull(volumes);
        ArgumentNullException.ThrowIfNull(captureSettings);
        frame.CheckUsable();
        frame.CheckCompatible(_atlas);
        integrator.ValidateFrame(frame);
        if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y) || !float.IsFinite(origin.Z))
            throw new ArgumentOutOfRangeException(nameof(origin));
        var (viewportWidth, viewportHeight) = viewport ?? frame.Size;
        var projection = captureSettings.GetProjection(viewportWidth, viewportHeight);
        RetireCapture(frame);
        ValidateExpiration();

        _originMoved = origin.X != _origin.X || origin.Y != _origin.Y || origin.Z != _origin.Z;
        if (_originMoved && _capture is not null)
            throw new InvalidOperationException("The cache already recorded work at another origin in this frame.");
        bool newGeneration = !ReferenceEquals(_integrator, integrator) || (!TemporalHistoryEnabled && _originMoved) ||
            _temporalHistory != TemporalHistoryEnabled || _captureDepthEncoding != CaptureDepthEncoding ||
            revision != _revision || _near != captureSettings.NearPlane || _far != captureSettings.FarPlane;
        if (newGeneration)
        {
            if (_capture is not null) throw new InvalidOperationException("The cache already recorded work in this frame.");
            Array.Clear(_phases);
            if (_integrator is not null)
            {
                if (Generation == LastPackedGeneration)
                {
                    Generation = 0;
                    _initialized = false;
                }
                else Generation++;
            }
            _integrator = integrator;
            _temporalHistory = TemporalHistoryEnabled;
            _captureDepthEncoding = CaptureDepthEncoding;
            _revision = revision;
            _near = captureSettings.NearPlane;
            _far = captureSettings.FarPlane;
        }

        if (TemporalHistoryEnabled && _originMoved)
        {
            if (_originRevision == uint.MaxValue)
            {
                _originRevision = 0;
                Array.Fill(_phaseOrigins, uint.MaxValue);
            }
            else _originRevision++;
        }
        _origin = origin;
        float now = ElapsedSeconds;
        _recordStride = CheckerboardSize;
        BuildWork(captureSettings.View, projection, now);
        LastIntegratedRayCount = 0;
        LastCaptureRegionCount = 0;
        LastMissingTileUpdates = LastStaleTileUpdates = 0;
        LastUpdatedTileCount = 0;
        if (_work.Count == 0) return false;

        _capture = frame;
        if (SynchronizeCheckerboard) _framePhase = _work[0].Phase;
        try
        {
            frame.SetView(captureSettings);
            if (!_initialized)
            {
                var zero = new ForgeColorAttachmentOptions { ClearColor = default };
                frame.BeginPass(_atlas, new ForgeRenderPassOptions { ColorAttachments = [zero, zero, zero, zero, zero, zero] });
                frame.LabelGpuPass("Volume cache initialize");
                frame.EndPass();
                _initialized = _clearedInCapture = true;
            }

            _store.SetUInt("CheckerboardSize", _recordStride);
            _store.SetUInt("CacheGeneration", Generation);
            _store.SetFloat("CacheSampleTime", now);
            _store.SetBool("TemporalHistory", TemporalHistoryEnabled);
            _store.SetFloat("TemporalWindow", TemporalWindowSeconds);
            _store.SetVector("CaptureOrigin", origin);
            foreach (var region in _work)
            {
                uint phaseX = region.Phase % _recordStride, phaseY = region.Phase / _recordStride;
                uint width = SampleCount(region.Width, phaseX), height = SampleCount(region.Height, phaseY);
                if (width > 0 && height > 0)
                {
                    if (TemporalHistoryEnabled) CopyHistory(frame, region, width, height, now);
                    var mapping = new ForgeVolumeRayMapping(origin, Resolution, region.X + phaseX, region.Y + phaseY, _recordStride);
                    var view = CaptureView(captureSettings, origin, region, phaseX, phaseY, width, height);
                    ForgeVolumeRayMapping.Bind(_coreDepth.Parameters, mapping);
                    var scene = GetCaptureTarget(width, height);
                    frame.SetView(view);
                    frame.BeginPass(scene);
                    if (OpaqueWorldToUnitSphere is { } core)
                    {
                        _coreDepth.SetMatrix("OpaqueWorldToUnitSphere", core);
                        _coreDepth.SetUInt("DepthEncoding", (uint)CaptureDepthEncoding);
                        _coreDepth.SetVector("CaptureSize", new FVector4(width, height, 0, 0));
                        frame.LabelGpuPass("Volume cache opaque boundary");
                        frame.Draw(_quad, _coreDepth);
                    }
                    frame.EndPass();
                    _volumes.RecordVolumes(frame, scene, view, volumes, CaptureDepthEncoding, rayMapping: mapping);
                    _volumes.Bind(integrator.Parameters);
                    integrator.ExecuteWithTargets(frame, width, height, _captureBindings, view: view);
                    StoreRegion(frame, integrator, region);
                    LastIntegratedRayCount += (ulong)width * height;
                    LastCaptureRegionCount++;
                    _recordedRegions++;
                }

                for (uint y = region.Y; y < region.Y + region.Height; y += TileSize)
                    for (uint x = region.X; x < region.X + region.Width; x += TileSize)
                    {
                        var index = TileIndex(region.Face, x / TileSize, y / TileSize);
                        int timeIndex = PhaseIndex(index, region.Phase);
                        bool missing = region.Phase == _phases[index];
                        _pending.Add(new(index, region.Phase, _phases[index], _phaseTimes[timeIndex], _phaseOrigins[timeIndex]));
                        if (missing) _phases[index]++;
                        _phaseTimes[timeIndex] = now;
                        _phaseOrigins[timeIndex] = _originRevision;
                        _queued[index] = true;
                        if (Width - x <= phaseX || Resolution - y <= phaseY) continue;
                        LastUpdatedTileCount++;
                        if (missing) LastMissingTileUpdates++;
                        else LastStaleTileUpdates++;
                    }
            }
            frame.SetView(captureSettings);
        }
        catch
        {
            Array.Clear(_phases);
            Array.Clear(_queued);
            _pending.Clear();
            _capture = null;
            _initialized = _clearedInCapture = false;
            _recordedRegions = 0;
            _framePhase = null;
            throw;
        }
        return LastIntegratedRayCount != 0;
    }

    private uint SampleCount(uint extent, uint phase) =>
        extent <= phase ? 0 : (extent - 1 - phase) / _recordStride + 1;

    private void RetireCapture(ForgeFrame frame)
    {
        if (_capture is null || ReferenceEquals(_capture, frame)) return;
        if (!_capture.IsDisposed) throw new InvalidOperationException("Finish the previous cache update frame first.");
        bool submitted = _capture.WasPresented;
        foreach (var entry in _pending)
        {
            if (!submitted)
            {
                _phases[entry.Tile] = entry.PreviousFilled;
                _phaseTimes[PhaseIndex(entry.Tile, entry.Phase)] = entry.PreviousTime;
                _phaseOrigins[PhaseIndex(entry.Tile, entry.Phase)] = entry.PreviousOriginRevision;
            }
            _queued[entry.Tile] = false;
        }
        if (!submitted && _clearedInCapture) _initialized = false;
        _pending.Clear();
        _clearedInCapture = false;
        _recordedRegions = 0;
        _framePhase = null;
        _capture = null;
    }

    private int TileIndex(uint face, uint x, uint y) => (int)((face * _tilesY + y) * _tilesX + x);

    private int PhaseIndex(int tile, uint phase) => checked((int)(tile * PhaseCount + phase));

    private void ValidateExpiration()
    {
        if (!float.IsFinite(TemporalWindowSeconds) || TemporalWindowSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(TemporalWindowSeconds));
        if (!Enum.IsDefined(CaptureDepthEncoding)) throw new ArgumentOutOfRangeException(nameof(CaptureDepthEncoding));
        if (!Enum.IsDefined(Filter)) throw new ArgumentOutOfRangeException(nameof(Filter));
        if (!Enum.IsDefined(ExpirationPolicy)) throw new ArgumentOutOfRangeException(nameof(ExpirationPolicy));
        if (!(SoftExpirationSeconds > 0) || !(HardExpirationSeconds > 0) ||
            (float.IsFinite(SoftExpirationSeconds) && SoftExpirationSeconds > HardExpirationSeconds))
            throw new InvalidOperationException("Set positive expiration times in order, or infinity to disable a threshold.");
        if (MaxCaptureRegionsPerFrame < 0) throw new ArgumentOutOfRangeException(nameof(MaxCaptureRegionsPerFrame));
        if (MaxTilesPerFrame < 0) throw new ArgumentOutOfRangeException(nameof(MaxTilesPerFrame));
    }

    private void BuildWork(FMatrix4x4 view, FMatrix4x4 projection, float now)
    {
        _work.Clear();
        _candidates.Clear();
        Array.Clear(_missing);
        uint visibleFaces = 0;
        LastVisibleTileCount = 0;
        for (uint face = 0; face < 1; face++)
        {
            var forward = ClipDirection(Forward[face], view, projection);
            var right = ClipDirection(Right[face], view, projection);
            var down = ClipDirection(-Up[face], view, projection);
            if (!Visible(forward, right, down, 0, 0, Width, Height)) continue;
            visibleFaces |= 1u << (int)face;
            for (uint y = 0; y < _tilesY; y++)
                for (uint x = 0; x < _tilesX; x++)
                {
                    uint left = x * TileSize, top = y * TileSize;
                    var visible = Visible(forward, right, down, left, top,
                        Math.Min(left + TileSize, Width), Math.Min(top + TileSize, Resolution));
                    if (!visible) continue;
                    LastVisibleTileCount++;
                    var index = TileIndex(face, x, y);
                    if (!_queued[index]) QueueCandidate(index, left, top, now);
                }
        }

        int availableTiles = Math.Max(0, MaxTilesPerFrame - _pending.Count);
        if (SynchronizeCheckerboard || availableTiles < _candidates.Count || MaxCaptureRegionsPerFrame != int.MaxValue)
            _candidates.Sort(static (a, b) =>
            {
                int priority = a.Priority.CompareTo(b.Priority);
                if (priority != 0) return priority;
                int age = b.Age.CompareTo(a.Age);
                return age != 0 ? age : a.Tile.CompareTo(b.Tile);
            });

        if (SynchronizeCheckerboard && _candidates.Count > 0)
        {
            uint phase = _framePhase ?? _candidates[0].Phase;
            if (_framePhase is null && _candidates[0].Priority <= 1)
            {
                foreach (var candidate in _candidates)
                {
                    if (candidate.Priority != _candidates[0].Priority) break;
                    phase = Math.Min(phase, candidate.Phase);
                }
            }
            for (var i = _candidates.Count - 1; i >= 0; i--)
            {
                var candidate = _candidates[i];
                if (candidate.Phase == phase) continue;
                if (_phases[candidate.Tile] < PhaseCount)
                {
                    _candidates.RemoveAt(i);
                    continue;
                }
                // A filled tile may prefer another oldest phase. It must still refresh
                // this frame's global phase when stale, rather than disappear from work.
                var index = PhaseIndex(candidate.Tile, phase);
                var age = now - _phaseTimes[index];
                var moved = TemporalHistoryEnabled && _phaseOrigins[index] != _originRevision;
                if (moved || age >= Math.Min(SoftExpirationSeconds, HardExpirationSeconds))
                    _candidates[i] = new(candidate.Tile, phase,
                        moved || age >= HardExpirationSeconds ? (byte)2 : (byte)3, age);
                else _candidates.RemoveAt(i);
            }
        }
        int prioritizedCount = Math.Min(_candidates.Count, availableTiles);

        for (int i = 0; i < prioritizedCount; i++)
        {
            var candidate = _candidates[i];
            _missing[candidate.Tile] = candidate.Phase + 1;
            _selectionRanks[candidate.Tile] = i;
        }

        for (uint face = 0; face < 1; face++)
        {
            if ((visibleFaces & (1u << (int)face)) == 0) continue;
            // Batch neighbors with the same phase after selecting the tiles for this frame.
            for (uint y = 0; y < _tilesY; y++)
                for (uint x = 0; x < _tilesX; x++)
                {
                    var phase = _missing[TileIndex(face, x, y)];
                    if (phase == 0) continue;
                    uint endX = x + 1, endY = y + 1;
                    while (endX < _tilesX && _missing[TileIndex(face, endX, y)] == phase) endX++;
                    while (endY < _tilesY && HasRun(face, x, endX, endY, phase)) endY++;
                    int rank = int.MaxValue;
                    for (uint row = y; row < endY; row++)
                        for (uint column = x; column < endX; column++)
                        {
                            var tile = TileIndex(face, column, row);
                            rank = Math.Min(rank, _selectionRanks[tile]);
                            _missing[tile] = 0;
                        }
                    uint left = x * TileSize, top = y * TileSize;
                    _work.Add(new(face, left, top, Math.Min(endX * TileSize, Width) - left,
                        Math.Min(endY * TileSize, Resolution) - top, (uint)phase - 1, rank));
                }
        }

        int availableRegions = Math.Max(0, MaxCaptureRegionsPerFrame - _recordedRegions);
        if (_work.Count > availableRegions)
        {
            _work.Sort(static (a, b) => a.Rank.CompareTo(b.Rank));
            _work.RemoveRange(availableRegions, _work.Count - availableRegions);
        }
    }

    private void QueueCandidate(int tile, uint x, uint y, float now)
    {
        if (_phases[tile] < PhaseCount)
        {
            _candidates.Add(new(tile, _phases[tile], _phases[tile] == 0 ? (byte)0 : (byte)1, 0));
            return;
        }

        float refresh = Math.Min(SoftExpirationSeconds, HardExpirationSeconds);
        if (!float.IsFinite(refresh) && !TemporalHistoryEnabled) return;
        float age = 0;
        uint oldest = 0;
        bool motion = false;
        for (uint phase = 0; phase < PhaseCount; phase++)
        {
            if (Width - x <= phase % CheckerboardSize || Resolution - y <= phase / CheckerboardSize) continue;
            int index = PhaseIndex(tile, phase);
            float candidateAge = now - _phaseTimes[index];
            bool moved = TemporalHistoryEnabled && _phaseOrigins[index] != _originRevision;
            if (!(moved && !motion || moved == motion && candidateAge > age)) continue;
            motion = moved;
            age = candidateAge;
            oldest = phase;
        }

        if (age >= refresh || motion)
            _candidates.Add(new(tile, oldest, motion || age >= HardExpirationSeconds ? (byte)2 : (byte)3, age));
    }

    private bool HasRun(uint face, uint start, uint end, uint y, uint phase)
    {
        for (uint x = start; x < end; x++)
            if (_missing[TileIndex(face, x, y)] != phase) return false;
        return true;
    }

    // X and Y are homogeneous clip coordinates. Z holds W (forward distance).
    private static FVector3 ClipDirection(FVector3 direction, FMatrix4x4 view, FMatrix4x4 projection)
    {
        var local = view * new FVector4(direction.X, direction.Y, direction.Z, 0);
        return new(local.X * projection.M00, local.Y * projection.M11, -local.Z);
    }

    private bool Visible(FVector3 forward, FVector3 right, FVector3 down,
        uint left, uint top, uint rightEdge, uint bottom, float extraSupport = 0)
    {
        float support = 3 + 2 * (CheckerboardSize - 1) + extraSupport;
        float u0 = (left - support) / Width, u1 = (rightEdge + support) / Width;
        float v0 = Math.Clamp((top - support) / Resolution, 0, 1), v1 = Math.Clamp((bottom + support) / Resolution, 0, 1);
        float phi = ((u0 + u1) * .5f - .5f) * 2 * MathF.PI;
        float theta0 = MathF.Acos(1 - 2*v0), theta1 = MathF.Acos(1 - 2*v1);
        float theta = (theta0 + theta1) * .5f;
        float radius = (theta1-theta0)*.5f + (u1-u0)*MathF.PI;
        if (radius >= MathF.PI/2) return true;
        var center = forward * (MathF.Sin(theta)*MathF.Cos(phi)) + right * (MathF.Sin(theta)*MathF.Sin(phi)) - down * MathF.Cos(theta);
        // Bound each clip-plane linear functional using its norm in the world basis.
        float margin = MathF.Sin(radius);
        bool Overlap(float c, float a, float b, float d) => c >= -margin * MathF.Sqrt(a*a+b*b+d*d) - 1e-5f;
        return Overlap(center.Z, forward.Z,right.Z,down.Z) &&
            Overlap(center.Z+center.X,forward.Z+forward.X,right.Z+right.X,down.Z+down.X) &&
            Overlap(center.Z-center.X,forward.Z-forward.X,right.Z-right.X,down.Z-down.X) &&
            Overlap(center.Z+center.Y,forward.Z+forward.Y,right.Z+right.Y,down.Z+down.Y) &&
            Overlap(center.Z-center.Y,forward.Z-forward.Y,right.Z-right.Y,down.Z-down.Y);
}

    private ForgeView CaptureView(ForgeView settings, FVector3 origin, CaptureRegion region,
        uint phaseX, uint phaseY, uint width, uint height)
    {
        return settings with { View = new FMatrix4x4(1,0,0,-origin.X, 0,1,0,-origin.Y, 0,0,1,-origin.Z, 0,0,0,1) };
}

    private ForgeRenderTarget GetCaptureTarget(uint width, uint height)
    {
        if (_captureScene is { } existing && existing.Options.Width == width && existing.Options.Height == height)
            return existing;
        var scene = _context.CreateRenderTarget(new(width, height) { ColorFormat = ForgeRenderTargetColorFormat.Rgba16Float });
        _captureScene?.Dispose();
        _captureScene = scene;
        _captureBindings["Scene"] = scene;
        return scene;
    }

    private void CopyHistory(ForgeFrame frame, CaptureRegion region, uint width, uint height, float now)
    {
        if (_historyScratch?.Options.Width != width * 2 || _historyScratch.Options.Height != height * 2)
        {
            _historyScratch?.Dispose();
            _historyScratch = _context.CreateRenderTarget(new(width * 2, height * 2)
            {
                ColorFormat = ForgeRenderTargetColorFormat.Rgba32Float,
                DepthFormat = ForgeRenderTargetDepthFormat.None
            });
        }
        foreach (var name in new[] { "Radiance", "Transmittance", "Bounds", "OriginWeight", "StartRadiance", "StartTransmittance" })
        {
            using var source = _atlas.GetColorTexture(name);
            _historyCopy.SetTexture("Previous" + name, source);
        }
        _historyCopy.SetUInt("CaptureFace", region.Face);
        _historyCopy.SetUInt("Resolution", Resolution);
        _historyCopy.SetUInt("CheckerboardSize", _recordStride);
        _historyCopy.SetUInt("Phase", region.Phase);
        _historyCopy.SetVector("Region", new FVector4(region.X, region.Y, region.Width, region.Height));
        _historyCopy.SetVector("CaptureOrigin", _origin);
        _historyCopy.SetFloat("CacheNow", now);
        _historyCopy.SetVector("HistorySize", new FVector4(width, height, 0, 0));
        frame.BeginPass(_historyScratch);
        frame.LabelGpuPass("Volume history sparse snapshot");
        try { frame.Draw(_quad, _historyCopy); }
        finally { frame.EndPass(); }
    }

    private void StoreRegion(ForgeFrame frame, ForgeRenderPipeline integrator, CaptureRegion region)
    {
        using var radiance = integrator.GetColorTexture("Integrated", "Radiance");
        using var transmittance = integrator.GetColorTexture("Integrated", "Transmittance");
        _store.SetTexture("SourceRadiance", radiance);
        _store.SetTexture("SourceTransmittance", transmittance);
        using var history = TemporalHistoryEnabled ? _historyScratch!.GetColorTexture() : integrator.GetColorTexture("Integrated", "Radiance");
        _store.SetTexture("HistoryPacked", history);
        _store.SetVector("HistorySize", new FVector4(SampleCount(region.Width, region.Phase % _recordStride),
            SampleCount(region.Height, region.Phase / _recordStride), 0, 0));
        for (var layer = 0; layer <= ForgeVolumePass.IntervalCapacity; layer++)
        {
            using var texture = _volumes.GetIntervalTexture(layer);
            _store.SetTexture(layer == ForgeVolumePass.IntervalCapacity ? "Overflow" : $"Interval{layer}", texture);
        }

        _store.SetUInt("Face", region.Face);
        _store.SetUInt("Phase", region.Phase);
        _store.SetVector("Region", new FVector4(region.X, region.Y, region.Width, region.Height));
        frame.BeginPass(_atlas, new ForgeRenderPassOptions { ColorLoad = ForgeAttachmentLoadOperation.Load });
        frame.LabelGpuPass("Volume cache store tiles");
        try { frame.Draw(_quad, _store); }
        finally { frame.EndPass(); }
    }

    /// <summary>Reconstructs the cache in the current view and composes it over the opaque scene.</summary>
    /// <param name="frame">Acquired frame.</param>
    /// <param name="scene">Full-resolution opaque color and depth.</param>
    /// <param name="view">Opaque camera, positioned at the cache origin.</param>
    /// <param name="depthEncoding">Encoding of the opaque scene depth.</param>
    /// <param name="output">Separate output matching the scene size, or null for the window.</param>
    /// <param name="fallbackRadiance">Optional full-resolution optical radiance for incompatible rays.</param>
    /// <param name="fallbackTransmittance">Matching full-resolution RGB transmittance.</param>
    public void RecordComposite(ForgeFrame frame, ForgeRenderTarget scene, ForgeView view,
        ForgeVolumeDepthEncoding depthEncoding = ForgeVolumeDepthEncoding.Perspective, ForgeRenderTarget? output = null,
        ForgeTexture? fallbackRadiance = null, ForgeTexture? fallbackTransmittance = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(view);
        if (!Enum.IsDefined(depthEncoding)) throw new ArgumentOutOfRangeException(nameof(depthEncoding));
        if ((fallbackRadiance is null) != (fallbackTransmittance is null))
            throw new ArgumentException("Supply both optical fallback textures.");
        if (ReferenceEquals(scene, output)) throw new ArgumentException("The composite samples the opaque scene.", nameof(output));
        var size = output is null ? frame.Size : (output.Options.Width, output.Options.Height);
        if (size != (scene.Options.Width, scene.Options.Height))
            throw new ArgumentException("Scene and reconstruction output must have the same size.", nameof(output));
        RetireCapture(frame);
        if (!_initialized)
            throw new InvalidOperationException("Record the cache before composing it.");

        using var color = scene.GetColorTexture();
        using var depth = scene.GetDepthTexture();
        using var radiance = _atlas.GetColorTexture("Radiance");
        using var transmittance = _atlas.GetColorTexture("Transmittance");
        using var bounds = GetBoundsTexture();
        using var origins = _atlas.GetColorTexture("OriginWeight");
        _composite.SetTexture("CacheOriginWeight", origins);
        using var startRadiance = _atlas.GetColorTexture("StartRadiance");
        using var startTransmittance = _atlas.GetColorTexture("StartTransmittance");
        _composite.SetTexture("CacheStartRadiance", startRadiance);
        _composite.SetTexture("CacheStartTransmittance", startTransmittance);
        _composite.SetBool("TemporalHistory", TemporalHistoryEnabled);
        _composite.SetTexture(color);
        _composite.SetDepthTexture(depth);
        _composite.SetTexture("CacheRadiance", radiance);
        _composite.SetTexture("CacheTransmittance", transmittance);
        _composite.SetTexture("CacheBounds", bounds);
        _composite.SetTexture("FallbackRadiance", fallbackRadiance ?? radiance);
        _composite.SetTexture("FallbackTransmittance", fallbackTransmittance ?? transmittance);
        _composite.SetBool("HasFallback", fallbackRadiance is not null);
        _composite.SetBool("HasOpticalBoundary", OpticalWorldToUnitSphere.HasValue);
        _composite.SetMatrix("OpticalWorldToUnitSphere", OpticalWorldToUnitSphere ?? FMatrix4x4.Identity);
        _composite.SetBool("HasOpaqueBoundary", OpaqueWorldToUnitSphere.HasValue);
        _composite.SetMatrix("OpaqueWorldToUnitSphere", OpaqueWorldToUnitSphere ?? FMatrix4x4.Identity);
        _composite.SetUInt("VolumeDepthEncoding", (uint)depthEncoding);
        ValidateExpiration();
        _composite.SetVector("CacheOrigin", _origin);
        _composite.SetUInt("CacheGeneration", Generation);
        _composite.SetUInt("SpatialFilter", (uint)Filter);
        _composite.SetUInt("ExpirationPolicy", (uint)ExpirationPolicy);
        _composite.SetFloat("CacheNow", ElapsedSeconds);
        _composite.SetFloat("SoftExpiration", float.IsFinite(SoftExpirationSeconds) ? SoftExpirationSeconds : -1);
        _composite.SetFloat("HardExpiration", float.IsFinite(HardExpirationSeconds) ? HardExpirationSeconds : -1);

        frame.SetView(view);
        frame.BeginPass(output);
        frame.LabelGpuPass("Volume cache composite");
        try { frame.Draw(_quad, _composite); }
        finally { frame.EndPass(); }
    }

    internal ForgeTexture GetBoundsTexture() => _atlas.GetColorTexture("Bounds");

    /// <inheritdoc />
    public void Dispose()
    {
        _quad.Dispose();
        _composite.Dispose();
        _coreDepth.Dispose();
        _historyCopy.Dispose();
        _historyScratch?.Dispose();
        _store.Dispose();
        _captureScene?.Dispose();
        _atlas.Dispose();
    }
}
