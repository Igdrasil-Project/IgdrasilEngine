---
title: Rendering execution and validation
category: Architecture
---

## Stage 0: current implementation (2026-12-10)

This investigation uses the working tree only. No Git history, diffs or commit metadata were inspected. Implementation and task notes are AI-assisted.

| Area | Source and responsibility | Classification |
| --- | --- | --- |
| ECS submission | `Engine/Rendering/SceneRenderer.cs`: Capture selects a camera, captures world transforms, assigns stable mesh indices; Draw resolves asset/direct resources | EXISTING WORKAROUND: grouping complete pipelines by instance |
| Object data | `SceneRenderItem.cs` captures Entity, MeshRenderer and world matrix; `Components/MeshRenderer.cs` holds non-owning mesh/material/pipeline bindings | ALREADY FIXED in current source: pipeline callback passes item.Transform; GPU equivalence requires validation |
| Frame | `BifrostWrapper/Forge/ForgeFrame.cs`, native `Forge/Frame.cpp`: queue per-draw transform, IDs and parameter/texture snapshots; native pass retains resources | REQUIRES VALIDATION: material/pipeline equivalence and multi-object depth |
| Scheduling | `ForgeRenderPipeline.cs`, `ForgeRenderPipelinePlan.cs`: whole pipeline execution, stable Order/declaration sorting, local input validation | ARCHITECTURAL LIMITATION: no cross-pipeline schedule, external targets or dependencies |
| Resource resolution | `ForgeMaterialCompiler.cs`, `ForgeParameterLayout.cs`, runtime asset cache: pass compilation and named parameters | REQUIRES VALIDATION: multi-material snapshots |
| Targets | `ShaderRenderTargetDefinition.cs`, `ForgeRenderPipeline.Resize`: pipeline owns local targets and sampled views; replacement is transactional | CONFIRMED BUG in source: SceneRenderer passes hardcoded 1600x900; resize needs executable regression |
| Attachments | `ShaderPassExecution.cs`, `ForgeRenderPassOptions.cs`, native `WindowStateRendering.cpp`: independent load/store, content validation, feedback rejection | REQUIRES VALIDATION: shared geometry accumulation; do not globally substitute Load |
| Synchronization | native `WindowStateRendering.cpp`, `WindowStateCompute.cpp`, `Texture.cpp / Detail/TextureState.h`: barriers/layouts, graphics/compute/transfer, per-slot retention | REQUIRES VALIDATION with actual Vulkan output |
| Fullscreen | Rune execution parser injects fullscreen vertex; pipeline owns fullscreen triangle | ALREADY FIXED: fullscreen implementation exists; no renderer-level independent effect registration |
| Builtins | Rune lowerer binding14 reads appended CameraUniforms; native FrameUniforms prefix offsets asserted; binding0 visible Vertex and Fragment | ALREADY FIXED: Projection/InverseProjection; ARCHITECTURAL LIMITATION: automatic dimensions and view aliases missing |
| Tests | `IgdrasilProjectTests/Tests/Integration/Forge*Scenario.cs` and matching NUnit fixtures; unit plan/parser/builder tests | Reuse these tests and RGBA/uint readback, not a new framework |

## Validation policy

Build and run each implementation stage before advancing. Record executed commands, exit codes and acceptance results here; source inspection alone is not a PASS. Shader tracing/numerical SSR code is outside this change.

## Final execution model

1. Capture the selected ECS camera and object world matrices; resolve non-owning mesh/material/pipeline resources.
2. Submit objects to the existing Forge pipelines, preserving transform, GUID/mesh index, ID mode and per-draw parameters.
3. Compose a pass schedule. Geometry and its prerequisites precede independent post-processing; explicit dependencies and shared-resource writers precede readers. No dictionary order defines execution.
4. Batch only compatible geometry on the same explicit output, with identical attachment declarations and no dependency between the batch members.
5. Execute camera effects once in registration order. Present once; frame slots retain queued native resources until their fences complete.

See [Forge scheduling](../../../BifrostWrapper/Docs/forge/scheduling/) for Scope,
After, resource imports and deterministic tie-breaking.

## Independent camera effects

~~~csharp
var camera = new SceneCamera { RenderScale = 1 };
camera.PostProcessing.Add(ssrEffect); // ordinary objects keep their diffuse material/pipeline
camera.PostProcessing.Add(toneMappingEffect);
cameraEntity.AddComponent(camera);
~~~

The list is non-owning and runtime-only. Create effects on the rendering thread
and dispose them with other graphics resources before closing the context.
The host disposes its SceneRenderer and its owned images on shutdown.

Renderer-owned targets are local to the selected camera rendering invocation:
Scene defaults to RGBA8 + Depth32FloatStencil8 (SceneColorFormat can select linear HDR), single-sample, scaled from acquired
frame dimensions. Two distinct intermediate targets have the same dimensions
and layout. They are reused between frames and transactionally replaced on
effective size/scale/context changes. Only the active camera's allocation is
cached; switching cameras does not retain a separate permanent image set.

An effect declares External On targets named Scene and/or Previous.
Scene always references completed original geometry color/depth.
Previous references the preceding effect output (Scene for the first effect).
Declare matching color formats, Size Viewport and Scale 1 for these imports.
Scene declares Depth32FloatStencil8 when depth is sampled; Previous should use
DepthFormat None. Scene depth is preserved when previous color has been processed.
Additional local targets, color attachment inputs and compute intermediate
passes remain available through existing Rune declarations.

Each registered effect must contain no Draw Scene/Object-scoped work and must end
with a fullscreen External On Output pass (legacy terminal Window is redirected).
All effects write alternating composition targets. One final built-in fullscreen
pass presents the accumulated result to the window or explicit Draw output.
There is never simultaneous sampling/writing of that image. Effects use
registration order; internal After/Order still apply within each effect.

ScenePostEffect adds Enabled, explicit custom Targets and TextureInputs property
routes. See the [complete composition contract and two-effect example](../../../BifrostWrapper/Docs/forge/post-processing/).

Geometry compatible with automatic camera effects consists of direct materials
and geometry-only pipelines targeting Window. Combined geometry/post-processing
pipelines remain supported standalone, but combining them with camera effects
is rejected explicitly. For arbitrary shared MRT/MSAA/ID/storage formats or
custom resource names use ForgeRenderSchedule with explicit imported targets.
The camera convenience path is not a new general render graph.

RenderScale applies to the scene and effect intermediates while a camera effect
chain is active. The final output keeps its actual extent. Rune input-size
queries distinguish these sizes. Projection still describes the current output
Pass; if source depth has a different aspect/camera, use the source's explicit
matrix. No SSR tracing math or numerical parameters were changed.

RenderWorkbench keeps the original combined ssr.rune, adds ssr-effect.rune with
the identical SSR fragment/Properties, and registers it on SceneCamera.
Its Plane/Sphere/Cube/Torus/Cylinder/Cone geometry uses the ordinary diffuse
pipeline. The GPU integration test runs the actual diffuse and SSR sources,
with a second deterministic effect and two mesh types.

The independent SSR pass writes a local scene-sized Reflections target; a
separate Present pass scales the result. Thus source depth and the SSR output
use the same rounded dimensions even with RenderScale and odd viewport sizes.

PassExecuted is recording instrumentation, not a GPU timestamp. GetSceneColorTexture
and GetSceneDepthTexture return independently retained caller-disposable views
of original scene resources; SceneSize reports their actual dimensions.

## Scene lighting

Scene lighting is captured in the same owner-thread traversal as cameras and
geometry. Shared per-slot storage buffers and a separate scene descriptor set
leave the existing 400-byte FrameUniforms and set 0 bindings unchanged. See
[ECS lighting and Workbench](../scene-lighting/) and the
[shader-facing contract](../../../BifrostWrapper/Docs/forge/scene-lighting/).

## GPU profiling

ForgeWindow.GpuProfilingEnabled opts into native Vulkan timestamp queries for
the entire GPU frame and every logical graphics/compute pass. Core now exposes
TimestampQueryPool, reset/write commands, queue capabilities and nonblocking
slot completion status. Pools are owned per frame slot; results are read only
after that submission's fence completes, with availability and without WAIT.

TryGetGpuProfile consumes the latest completed immutable snapshot. It may lag
rendering; FrameSerial identifies its acquisition and DroppedProfiles reports
coalesced snapshots. Compatible geometry stays batched and retains individual
logical pass labels; no extra barriers are inserted between its draws. Pass
intervals may overlap and need not sum to frame time. CPU recording, acquisition
and presentation latency are excluded. See the [API guide](../../../BifrostWrapper/Docs/forge/gpu-profiling/).

Actual commands, acceptance statuses, remaining blockers and file inventory:
[validation report](./validation/).
