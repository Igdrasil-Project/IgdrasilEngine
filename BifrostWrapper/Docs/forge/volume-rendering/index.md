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
- The fixed capacity uses 100 bytes per opaque-target pixel for interval color and selection depth before allocator overhead, plus 160 bytes per allocated descriptor row. Each consuming material reserves six of Forge's eight named sampled texture slots.
- Debug modes show visible bounds coverage, interval count, entry, exit, length, volume ID, overflow, medium implementation ID, medium instance index and actual overlap of retained intervals. Bounds diagnostics use opaque-clipped intervals. Material density and other optical values belong to the user shader.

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
