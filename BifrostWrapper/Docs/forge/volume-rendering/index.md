---
title: Volume geometry and intervals
category: Forge
related-api:
  - ForgeVolumePass
  - ForgeVolume
  - BoundingSphere
  - RuneMediumInstance
---

# Volume geometry and intervals

A `ForgeVolume` links conservative spatial bounds to an instance of a Rune medium. Forge finds potential ray intervals; the consuming Rune shader samples the medium and integrates optical coefficients. A local sphere can contain a field with cavities, disconnected regions, animation or texture-defined density. The caller chooses a sphere that encloses the region of interest. Fields outside it are clipped, including tails of unbounded analytical distributions.

## Record and bind

```csharp
using var volumePass = new ForgeVolumePass(context, compiler);
ForgeVolume[] volumes =
[
    new(1, transform, new BoundingSphere(new FVector3(0, 0.3f, 0), 1.5f),
        new RuneMediumInstance(ImplementationId: 2, InstanceIndex: 5))
];

var effect = new ScenePostEffect(pipeline)
{
    PrepareInputs = (frame, opaqueScene, view) =>
    {
        volumePass.RecordVolumes(frame, opaqueScene, view, volumes);
        volumePass.Bind(pipeline.Parameters);
    }
};
camera.PostProcessing.Add(effect);
```

Record and consume the buffers on the same Forge frame and rendering thread. Supply the camera and original depth target that produced the opaque scene. The depth clear value is 1. Select `Perspective` for standard Forge depth or `Reciprocal` if the opaque shader writes `z / (1 + z)` for positive view-space depth. A manually drawn effect can use `volumePass.Bind(material)` and set the input color from the scene attachment.

Update `Transform`, `Bounds`, `Medium` or `Enabled` before recording the next frame. Enabled IDs must be unique and nonzero. The pass reads the current values, validates the matrix and local sphere, and packs visible descriptors. A positive `maximumDistance` optionally clips intervals in world units. Creating a volume with a linked implementation or updating its data requires no shader compilation. Link a new implementation into the Rune program before dispatching its ID.

The legacy `Record(..., IReadOnlyList<ForgeVolumeDescriptor>, ...)` overload remains available for box and ellipsoid clients. Use `RecordVolumes` and a local sphere for new clients. To migrate a centered ellipsoid, use a unit sphere and fold the old semi-axis scales into the instance transform, adjusting the medium's coordinates if it previously consumed unscaled local positions. To enclose a legacy box with the same local coordinates, use the box corner distance as the radius and have the medium return zero outside its own field.

## Spatial behavior and precision

The local sphere accepts a finite center and positive finite radius. The affine transform can translate, rotate, reflect, scale nonuniformly or shear it. Forge composes the sphere and camera transforms in double precision before narrowing the view-relative matrices for the GPU. It projects the corners of the enclosing box to a screen rectangle with a one-pixel margin. Bounds that cross the near plane use a fullscreen rectangle. The rectangle gates coverage and the analytic intersection decides which pixels receive an interval.

The unit camera ray is transformed into sphere coordinates. The intersection restores world distance after working with a unit direction in sphere space. It uses the squared perpendicular distance from the local origin to the ray, avoiding subtraction of two squared axial distances. Tangents with no positive length produce no interval. At a shared opaque boundary, a resulting sliver of at most two float steps is treated as contact. New sphere intervals start at the greater of sphere entry and the near-plane crossing and end at the earliest of sphere exit, opaque depth, far plane and optional maximum distance. The legacy overload preserves the zero-distance start when the camera is inside a bound.

Rendering matrices, ray parameters and stored distances are still float32. If an interval is thinner than the spacing between representable world distances, it may collapse. Supply camera-relative transforms for large world coordinates, especially before forming world sample positions in the medium shader. ForgeView currently supplies a perspective projection.

## Rune fullscreen input

Declare these properties on the consuming Rune shader. Use `DepthTexture On` on a manually drawn pass, or `InputDepth "Scene"` on a scheduled pass. Coordinates are zero-based integer pixels in the opaque target, typically `uint2(position.xy)` from `SV_Position` when the targets have the same size.

```rune
Properties
{
    UInt VolumeDepthEncoding = 0
    UIntTexture2D VolumeIntervals0 = ""
    UIntTexture2D VolumeIntervals1 = ""
    UIntTexture2D VolumeIntervals2 = ""
    UIntTexture2D VolumeIntervals3 = ""
    UIntTexture2D VolumeIntervals4 = ""
    UIntTexture2D VolumeDescriptors = ""
}
```

| Function | Result |
| --- | --- |
| `RuneGetVolumeRay(pixel)` | Camera origin and unit direction in rendering world coordinates |
| `RuneGetOpaqueDistance(pixel)` | Distance to opaque depth, or positive infinity for clear depth |
| `RuneGetVolumeIntervalCount(pixel)` | Retained count, from 0 to `RuneVolumeIntervalCapacity` |
| `RuneGetVolumeInterval(pixel, index)` | Entry, exit, volume ID and dense descriptor index |
| `RuneGetVolumeDescriptorCount()` | Enabled descriptors, including offscreen bounds |
| `RuneGetVolumeDescriptor(index)` | Volume ID, transform pair, local `BoundsCenter` and `BoundsRadius`, `MediumImplementationID` and `MediumInstanceIndex` |
| `RuneVolumeOverflowed(pixel)` | Whether at least one further visible interval exists |

`VolumeID` identifies the spatial object independently of the current submission order. `DescriptorIndex` is a table row assigned this frame. `MediumImplementationID` selects a linked Slang type. `MediumInstanceIndex` selects the consuming program's parameter and resource row. The interval index is local to a pixel.

## Link the medium

The abstract volume-integrator.runebase declares the medium contract and dispatcher. Import the medium module and bind it by name with Implements ... With .... Use pipeline.CreateInstance("Workbench::Atmosphere::Medium") and pass the result to ForgeVolume.FromInstance. Record the volume and bind the pass to the same consuming pipeline.

```slang
OpticalState RuneSampleVolumeMedium(RuneVolumeDescriptor volume, float3 worldPosition, float time)
{
    var input = Volume::Sampling::PrepareSample(volume.WorldToLocal, volume.MediumInstanceIndex,
        worldPosition, time);
    OpticalState result;
    RuneContracts::SampleOpticalMedium(volume.MediumImplementationID, input, result);
    return result;
}
```

The wrapper samples a linked implementation at any world position and returns vacuum for an unknown dispatch ID. Each medium reads its own typed optical parameters and defines where it contributes. The integrator sums samples within overlapping active intervals. Coefficients use rendering world length, with WorldToLocal applied to the sample position.

## Storage, synchronization and diagnostics

- Each retained layer is a single-sample `RGBA32Uint` target with the same dimensions as the opaque target. Channels hold entry bits, exit bits, volume ID and descriptor index. An ID of zero marks an empty texel.
- The pass keeps the first four intervals ordered by float32 entry rank relative to far distance and then by unsigned volume ID. The fifth target stores the next interval as evidence of overflow. Check the flag before treating the retained set as complete. Workbench defaults to integrating the retained intervals, which may omit contributions. Set OverflowMode to Highlight to mark these pixels or SceneOnly to use the original scene color there.
- The `RGBA32Uint` descriptor table is ten texels wide. Columns 0–3 and 4–7 contain the rows of the local-to-world and world-to-local matrices as float bits. Column 8 holds local center and radius as float bits. A radius of zero marks a legacy shape whose xyz channels contain its half-extents. Column 9 holds volume ID, legacy shape tag, implementation ID and instance index. The last allocated row stores the active count in column 0. All enabled volumes have descriptor rows, including bounds culled from the geometry pass. Out-of-range descriptor lookups return a zero record. The Rune aliases `MediumType` and `MediumParametersIndex` are retained for existing consumers.
- Each layer has private `Depth32Float` selection depth. Forge queues the passes in order. Bifrost barriers make attachment writes visible to later shaders. Each layer samples the preceding color image and writes a different image. Consumers in that frame sample the completed data without CPU readback.
- The fixed capacity uses 100 bytes per opaque-target pixel for interval color and selection depth before allocator overhead, plus 160 bytes per allocated descriptor row. Each consuming material reserves six of Forge's sixteen named sampled texture slots.
- Debug modes show visible bounds coverage, interval count, entry, exit, length, volume ID, overflow, medium implementation ID, medium instance index and actual overlap of retained intervals. Bounds diagnostics use opaque-clipped intervals. Material density and other optical values belong to the user shader.

## Spatial reconstruction

Use `ForgeVolumePass.CreateReconstruction` after recording an integrator that writes separate optical textures. Pass integrated linear RGB radiance, RGB transmittance and the opaque depth used at the optical sample locations. The three textures share the integrator's dimensions. The opaque scene and the output share the full-resolution dimensions.

```csharp
using var reconstruction = ForgeVolumePass.CreateReconstruction(context, compiler);
reconstruction.DepthEncoding = ForgeVolumeDepthEncoding.Reciprocal;
reconstruction.Filter = ForgeVolumeSpatialFilter.DepthAware;
// After integrating the optical buffers for this frame:
reconstruction.Record(frame, scene, view, radiance, transmittance, referenceDepth);
```

With a null output, the pass writes to the acquired window. Pass a separate render target to keep the result for further processing. The opaque attachments are sampled, and the pass writes the composed image after reconstructing the optical terms. Bilinear filtering samples exact texel centers before blending. The depth-aware filter compares relative view-space depths, separates finite surfaces from cleared depth and uses the opaque scene when all neighboring samples are incompatible. Nearest is useful for inspecting the original sampling grid. Radiance retains its HDR range and transmittance is bounded per channel. `DebugMode` exposes the optical terms, reference depth, filter weights and rejection.

## Directional volume cache

Create the cache once with `ForgeVolumePass.CreateDirectionalCache`. The cache captures visible regions of six 90-degree faces at a fixed origin, running the supplied Rune integrator for missing and scheduled stale tile phases. The integrator uses the same descriptors, intervals and linked media as its screen pass. It supplies an external `Scene` (RGBA16Float with Depth32FloatStencil8) and the outputs `Integrated/Radiance` and `Integrated/Transmittance`.

```csharp
using var cache = volumePass.CreateDirectionalCache(compiler, resolution: 128, tileSize: 16);
// Reuse the cache across frames. Bump mediaRevision when the capture's optical inputs change.
cache.Record(frame, origin, mediaRevision, integrationPipeline, volumes, view,
    viewport: (opaqueScene.Options.Width, opaqueScene.Options.Height));
cache.RecordComposite(frame, opaqueScene, view, ForgeVolumeDepthEncoding.Reciprocal);
```

The cache owns a 3×2 atlas of square faces ordered +X, −X, +Y, −Y, +Z, −Z. Two RGBA16Float attachments store radiance and RGB transmittance. One RGBA32Float attachment stores the entry and exit envelope in rendering world units, the packed generation and validity, and the sample time. A second stores the sample origin and a unit sample weight (the W channel remains reserved for compatibility). Two RGBA16Float attachments retain the displayed radiance and transmittance at the start of the current transition. The radiance alpha stores its duration. A capture with overflow marks the affected texels incompatible. The atlas payload is `384 × resolution²` bytes before alignment, plus a face-sized capture target and the integrator's resources. Forge records the passes in order, writing each face rectangle and retaining the atlas for later frames.

The position, pipeline, clip planes and explicit scene revision key the capture. The owner advances the revision when volume transforms, media, illumination or animation change. Camera orientation, FOV and viewport size change the set of requested tiles while retaining the existing generation. At each record call, the CPU tests tile footprints against the current frustum using the real viewport aspect ratio and a three-texel guard band for cross-face filtering. Adjacent tiles selected for the same phase are grouped into rectangular captures with cropped face views. The GPU integrates those rectangles at the original face texel centers. Scratch attachments match the rectangle dimensions, and the atlas stores only the captured rectangles. The pass needs no synchronous GPU readback.

A frame cancelled before presentation leaves its newly recorded tiles uncommitted. The current view still uses previously committed tiles. `LastVisibleTileCount`, `LastUpdatedTileCount`, and `LastIntegratedRayCount` count requested tiles, newly integrated tiles, and newly integrated samples respectively.

Composite taps that cross an edge are mapped to the adjacent face. At a cube vertex the diagonal tap averages the three incident corners. The shader blends optical terms before compositing. A ray whose opaque surface is in front of the envelope uses vacuum; a surface after the envelope uses the whole sample. A surface inside the envelope, a moved camera without a fresh capture or an overflow texel uses the optional full-resolution screen optical pair. When the caller omits that pair, those pixels display the opaque scene.

Call `Record` for the composite view before compositing. A new revision starts a generation. Per-ray parallax validation remains a later stage.

### Checkerboard updates

Set `checkerboardSize` to 2 or 4 when creating the cache. The default 1 fills a visible tile in a single update. The nominal tile size must be divisible by the block size. The last tile on a face may be smaller.

```csharp
using var cache = volumePass.CreateDirectionalCache(compiler, resolution: 128,
    tileSize: 16, checkerboardSize: 4);
```

Each visible tile advances its own phase once per presented frame. In phase `p`, the face texel at `(x, y)` is selected when `(x % size) + size * (y % size) == p`. A hidden tile keeps its phase, and a cancelled frame retries the same phase. Neighboring tiles at the same phase share a capture. The scratch target contains just the active lattice sites, so the geometry and optical integrator run at the sparse resolution. The store pass writes those exact texels into the atlas.

On the first frame, phase zero supplies a coarse grid across the view. When a fine texel is missing, the compositor interpolates its value from adjacent phase-zero samples. These predictions are used only for display. Opaque depth and interval overflow still govern compatibility. The frustum margin is enlarged to cover the coarse filter, including at the edges of cube faces.

| Mode | Integrated rays per update | Updates for full coverage | Rays per cycle |
| --- | ---: | ---: | ---: |
| Dense | 4,096 | 1 | 4,096 |
| 2×2 | 1,024 | 4 | 4,096 |
| 4×4 | 256 | 16 | 4,096 |

The Vulkan comparison used a stationary view selecting the same tiles for all three modes. These counts describe the integrator's ray workload per frame. The total over the full cycle is unchanged.

## Demos and validation

The engine's `RenderWorkbench/VolumeDemo` provides geometry diagnostics. Press **1–9** for bounds coverage, count, entry, exit, length, volume ID, overflow, implementation ID and instance index. Press **0** for overlap. Use **[** and **]** to select an interval and **C** to move the camera inside or outside.

With a built Bifrost library on the loader path and Slang installed, run from the engine root:

```sh
dotnet run --project RenderWorkbench/VolumeDemo -- --verify
```

The Space Exploration RenderWorkbench demonstrates linked media. Run its usual entry point with `--volume-demo=uniform|shell|torus|disk|disconnected|texture|mixed|instances|dynamic|occlusion|overflow`. The default is `mixed`. The `instances` case alternates one instance's density every two seconds. The `dynamic` case animates a thin field in a sphere. Use `--volume-demo=overflow` with `--volume-overflow=Highlight`, `SceneOnly` or `IntegrateAvailable` to compare overflow policies.

Engine GPU tests compare sphere intervals against a float64 CPU reference, exercise clipping in both depth encodings, verify stable ordering and overflow, read descriptors, and check original scene color and depth. The legacy demo verification also checks untouched attachments, compatibility and perspective/reciprocal depth.

## Performance sample

Windows Vulkan, RTX 3070 Laptop, 36 measured frames per configuration. The synthetic scene uses an overlapping grid of spheres of radius 0.85 and no opaque occluder. CPU is the median `LastPreparationTime` for capture, validation, culling and ordering. The table and interval measurements are GPU timestamp medians. Overflow is the fraction of target pixels with a fifth interval on the last frame. Memory is the attachment payload, before padding and allocator overhead.

| Resolution | Spheres | CPU preparation | GPU descriptor table | GPU intervals and overflow | Payload | Overflow pixels |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 800 × 450 | 6 | 0.067 ms | 0.008 ms | 0.509 ms | 34.33 MiB | 0% |
| 800 × 450 | 24 | 0.147 ms | 0.012 ms | 1.463 ms | 34.34 MiB | 8.66% |
| 1600 × 900 | 6 | 0.047 ms | 0.008 ms | 1.596 ms | 137.33 MiB | 0% |
| 1600 × 900 | 24 | 0.121 ms | 0.012 ms | 5.596 ms | 137.33 MiB | 8.66% |

The dispatcher is measured separately in the [Rune modular programs guide](../../../../Rune/Docs/modular-programs/). The count and screen coverage of intersecting bounds drive the geometry pass cost. These measurements do not include medium evaluation.

### Lazy expiration

```csharp
cache.ExpirationPolicy = ForgeVolumeCacheExpirationPolicy.AdaptiveExpiration;
cache.SoftExpirationSeconds = 2;
cache.HardExpirationSeconds = 8;
cache.MaxTilesPerFrame = 12;
```

By default both thresholds are infinite, work is uncapped and the cache reuses its samples indefinitely within a generation. Set positive thresholds in ascending order, with infinity disabling either threshold. Age is measured in monotonic real seconds since cache creation, independent of the simulation clock. The optional `TimeProvider` at cache construction enables deterministic replay of update timing.

| Policy | How the compositor uses samples in the current generation |
| --- | --- |
| `KeepUntilUpdated` | Full weight until replaced, including after a refresh threshold. |
| `SoftExpiration` | The filter gradually downweights samples after the soft threshold, with a minimum relative weight of 5%. |
| `HardExpiration` | Samples stop contributing at the hard threshold. |
| `AdaptiveExpiration` | Combines soft weighting and the hard age limit. |

Only visible tile phases are scheduled. Selection starts with empty tiles, then fills remaining checkerboard phases, refreshes samples past the hard threshold and finally refreshes those past the soft threshold. Within a refresh class, the oldest phase is selected first. `MaxTilesPerFrame` bounds tile-phase updates across all captures for a frame. Set it to zero to pause updates after initialization. `LastMissingTileUpdates` and `LastStaleTileUpdates` report the work recorded by the last call. Cancelled frames restore timestamps so pending refreshes can be retried.

Metadata channels B and A of the RGBA32Float attachment store `(generation << 2) | state` as an exact integer-valued float and the elapsed sample time as a float, respectively. State 0 means uninitialized, 1 valid and 2 overflow. A revision, origin, integrator or clip plane change immediately rejects older generations in the compositor while retaining the existing atlas storage. Physical clearing is needed on initial capture, recovery after a failed capture, or wraparound of the 22-bit generation. Filter taps with no usable sample are omitted and the remaining weights are normalized. With no compatible data the compositor uses the optional screen-space fallback optical pair, or the opaque scene.

### Opaque boundary for directional captures

Set `OpaqueWorldToUnitSphere` to the inverse transform of an opaque ellipsoid before recording the cache. The sparse capture writes this analytic surface into its private perspective depth target before recording volume intervals. Integration therefore stops at the near surface, including when the camera is inside the surrounding medium. The source scene color and depth remain untouched.

During composition a scene depth matching that surface can use the clipped optical sample. The matching tolerance is 2% of the larger of the ray distance and ellipsoid radius along the ray, allowing directional interpolation and terrain relief. Foreground geometry outside this tolerance rejects the cached sample. Advance the cache revision when the opaque boundary changes. Omitting fallback textures performs no additional integration for rejected or missing samples. These pixels retain the opaque scene while scheduled checkerboard updates fill the atlas. This boundary approximates a solid ellipsoid and cannot reproduce arbitrary foreground occluders or large terrain relief.
### Bounded capture recording

`MaxTilesPerFrame` bounds the integrated tile phases, while `MaxCaptureRegionsPerFrame` bounds their rectangular batches. Set both for an interactive caller. A batch with a one-pass optical integrator records nine render passes for capture depth, descriptors, five interval layers, integration and atlas storage. Fragmentation can produce many batches even when the total sample count is moderate.

Both budgets span every `Record` call in the same frame and default to unlimited for existing callers. Regions exceeding the batch budget remain pending for a later frame. They retain their previous texels, ages and checkerboard phases. Selection preserves missing/stale priorities before coalescing and ranks batches by their highest-priority member. Cancelling a frame returns its work to the queue. `LastCaptureRegionCount` reports the number of batches recorded by the latest call. A zero region budget pauses an already initialized cache.
Set `SynchronizeCheckerboard` to use one phase across every recorded region in a frame. Selection chooses the highest-priority visible work's phase and defers the other patterns. Under a tile or region budget the current phase can span multiple frames before all eligible visible tiles advance. Missing tiles can request the seed phase again when the view changes. Compositing still runs once after cache updates. This mode changes scheduling and uses the existing spatial reconstruction, with temporal persistence provided by the directional atlas.
### Rolling temporal accumulation

Set `TemporalHistoryEnabled` to retain previous optical samples during a rolling-origin or logical revision update. The fixed-origin behavior remains the default. Actual atlas clearing occurs on allocation, generation rollover, or recovery after a failed capture. Temporal composition accepts retained generations while the scheduler refreshes them. Origin revisions track stale phases without discarding other phases. Cancellation restores phase timestamps and origin revisions.

Each updated checkerboard lattice takes a sparse, packed RGBA32Float snapshot of previous radiance, transmittance, bounds and origin/weight. The store pass reads this snapshot and writes the atlas, avoiding attachment feedback. The snapshot adds one pass per capture and holds four quadrants at twice the sparse capture width and height. It is reused between regions. The persistent origin/weight and transition attachments add 192 MiB at a face resolution of 1024, for a total atlas size of 384 MiB.

`TemporalWindowSeconds` caps the display transition in real seconds. Each checkerboard revisit replaces the previous cycle's optical target; targets are not repeatedly averaged across cycles. The actual interval since that texel was updated caps the transition further. Translation measured in estimated cubemap texels shortens it, reaching zero at a full texel of displacement so newly sampled moving regions respond like cold regions. The displayed value transitions from a snapshot of the previous displayed optical terms, even in frames with no new samples. The sample timestamp advances when its update is recorded on the GPU. Overflow retains a usable previous sample. Soft expiration prioritizes refreshes while displayed temporal history retains full spatial confidence. Explicit hard-expiration policies can still reject old samples. Unsampled directions retain history until their phase is visited: the refresh cycle still depends on visibility and the tile/region budgets, rather than a fixed 4- or 16-frame timeout.

During rolling-origin refresh, reconstruction compares the generation and capture origin of phases inside each checkerboard cell. A newer nearby phase supplies a coarse interpolation for outdated fine samples until their own phase is revisited. Older anchors are excluded from that interpolation; the stored fine history remains in the atlas. This avoids alternating old/new contour samples without additional integration rays. Synchronized scheduling refreshes the selected phase in every eligible filled tile, even when that tile's individually oldest phase differs. Tile and capture-region budgets still bound the actual updates.
When an opaque ellipsoid boundary is configured, scene hits within its existing approximately 2% surface band are matched in ellipsoid-local radial coordinates. Comparing distances along a grazing ray is unstable: small terrain relief can otherwise reject the cached atmosphere and expose a patterned transition between terrain and the sphere LOD. Scene hits outside the surface band retain the normal opaque-depth compatibility check. Geometry inside that tolerance band is treated as part of the same approximate opaque core.
History is approximately reprojected by its interval midpoint and stored ray origin, with up to two direction corrections across cubemap faces. A single envelope cannot represent every depth in overlapping media. Large disocclusions and rapid local medium changes can still produce temporary history lag. Select a new cache for a different object or incompatible coordinate convention.

The game's atmosphere uses a planet-centered frame measured in equatorial radii. Its private captures use reciprocal depth, a near distance of 1e-8 radii and a far distance of 1e4 radii. Scene composition keeps the original scene projection and converts its depth using the scaled inverse view. This removes presentation-scale changes from optical history. Temporarily hidden media release their Rune instances and retain the optical atlas for the same body. Switching bodies or explicitly changing face resolution replaces that body's atlas.