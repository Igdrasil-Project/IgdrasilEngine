---
title: Rendering architecture validation — 2026-12-10
category: Validation
---

## Scope and evidence

AI-assisted changes; review is recommended for engine architecture. The current
working tree was the source of truth. No Git history, diffs or commit metadata
were inspected. Rendering tests use the existing IgdrasilProjectTests NUnit host
and its GPU scenarios/readback, plus the existing Linux smoke harness linking
the same scenario files. No new test framework was introduced.

## Executed builds and stage checks

All commands ran from the IgdrasilEngine root. TEMP and TMP were set to
artifacts/native-build-temp. Existing installed toolchain paths came from the
ForgeCube build script and existing native build helper.

| Stage | Actual outcome | Exit | Log under artifacts/ |
| --- | --- | --- | --- |
| Initial default test-host build | BLOCKED: existing legacy ShaderProgram references | 1 | render-stage1.log |
| 1: native Build | PASS | 0 | render-stage1-native.log |
| 1: direct/pipeline equivalence and existing tests | 20 PASS | 0 | render-stage1-scoped.log |
| 2: native Build / managed schedule tests | 40 PASS | 0 | render-stage2-native.log, render-stage2-tests.log |
| 3: explicit targets, Clear/Load, resize | 19 PASS | 0 | render-stage3-native.log, render-stage3-tests.log |
| 4: independent effects / lifecycle | 15 PASS | 0 | render-stage4-native.log, render-stage4-tests.log |
| 4: RenderWorkbench build | PASS | 0 | render-stage4-workbench.log |
| 5: clean Windows native Rebuild | PASS, five existing native logging linkage warnings | 0 | render-stage5-native.log |
| 5: actual Slang VS/FS/compute compilation and metadata | 10 PASS | 0 | render-stage5-compile-tests.log |
| 5: builtin GPU checks and Workbench | 23 PASS | 0 | render-stage5-gpu-tests.log |
| 5: Linux native CMake build | PASS, existing properties.h warning | 0 | render-stage5-linux-native.log |
| 6: synchronization, SPIR-V offsets, maximize/resize/restore | 23 PASS | 0 | render-stage6-native.log, render-stage6-tests.log |
| 7: initial broad regression | 125 PASS, one FAIL: disabled shader importer | 1 | superseded by final run |
| 7: Rune importer correction, packing and metadata | 10 PASS | 0 | render-stage7-packing.log |
| Final Intel regression | 126 PASS, zero failures/skips | 0 | render-final-intel.log |
| Latest Intel ECS reversal/Object scope checks | 4 PASS | 0 | render-final-latest-intel.log |
| Final NVIDIA GPU regression | 18 PASS, zero failures/skips | 0 | render-final-nvidia.log |
| Linux publish | PASS | 0 | render-final-linux-publish.log |
| Linux Vulkan/lavapipe | 11 scenario modes PASS | 0 | render-final-linux.log |
| Latest Linux ECS reversal/Object scope | 2 scenario modes PASS | 0 | render-final-latest-linux.log |
| Final RenderWorkbench build | PASS | 0 | render-final-workbench-build.log |
| Final SSR→Present resource wiring on NVIDIA | 1 PASS, fragment/Properties unchanged | 0 | render-final-ssr-target.log |
| Final SSR→Present resource wiring on Linux | 1 scenario PASS | 0 | render-final-ssr-linux.log |

Intermediate compile/setup failures were corrected and rerun. Counts are separate
runs, not a sum of distinct test cases. The final broad suite contains the
targeted earlier cases.

### Actual commands

~~~powershell
cmd /c artifacts\render-target-smoke\build-native.cmd
cmd /c artifacts\render-clean-native.cmd
wsl.exe -d Debian --exec cmake --build /mnt/d/Projects/CSharpProjects/IgdrasilEngine/Bifrost/obj/linux-x64/Release --config Release -j 3
dotnet build D:/Projects/CSharpProjects/SpaceExplorationProject/RenderWorkbench/RenderWorkbench.csproj -c Release --no-restore
dotnet publish artifacts/render-target-smoke/RenderTargetSmoke.csproj -c Release -r linux-x64 --self-contained false --no-restore -o artifacts/render-architecture-linux
~~~

The clean native helper is the existing helper with /t:Rebuild. Its actual
MSBuild invocation uses Bifrost/Bifrost.vcxproj, x64, Release, MSVC v142,
OutDir Bifrost/bin/win-x64/Release and VCTargetsPath from
D:/VisualStudio/Tools/MSBuild/Microsoft/VC/v160/.

The managed runs used:

~~~powershell
$env:IGDRASIL_TEST_SLANGC="$PWD/artifacts/.tool-cache/slang/2026.23/win-x64/bin/slangc.exe"
$env:IGDRASIL_TEST_VULKAN_DEVICE='Intel' # NVIDIA in the NVIDIA run
$env:IGDRASIL_TEST_WORKBENCH='D:/Projects/CSharpProjects/SpaceExplorationProject/RenderWorkbench'
$env:DISABLE_RTSS_LAYER='1'
dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore "-p:CustomAfterMicrosoftCommonTargets=$PWD/artifacts/render-validation.targets" --filter $filter
~~~

The final Intel rerun used --no-build after the successful importer/test-host
build. The full filter was:

~~~text
FullyQualifiedName~ForgeAutomatic|FullyQualifiedName~ForgeSceneExecution|FullyQualifiedName~ForgeBuiltinCompilation|FullyQualifiedName~ForgeRenderSchedule|FullyQualifiedName~ForgeComputePass|FullyQualifiedName~ForgeRenderTarget|FullyQualifiedName~ForgeIdentity|FullyQualifiedName~ForgeProperties|FullyQualifiedName~ForgeView|FullyQualifiedName~ForgeMaterialCompiler|FullyQualifiedName~ForgeRenderPass|FullyQualifiedName~BifrostForgeInterop|FullyQualifiedName~ForgePresentRegression|FullyQualifiedName~GameApplication|FullyQualifiedName~RuneShaderDefinition|FullyQualifiedName~PrecompiledShaderAsset|FullyQualifiedName~ShaderCompilerLibrary
~~~

Linux used Debian WSL, xvfb-run, the installed lavapipe ICD, LD_LIBRARY_PATH
pointing to Bifrost/bin/linux-x64/Release, the existing .NET Linux runtime under
artifacts/multibuild-smoke/dotnet-linux, and Linux Slang 2026.23. The modes were
scene, postscene, camera, resize, projection, identities, properties, compute,
automatic, application, workbench. This is Linux software Vulkan validation;
hardware GPU validation was performed on Windows Intel and NVIDIA.

## ShaderProgram follow-up: blocker resolved

WindowTest and PackerTests now use RuneShaderDefinition and Forge instead of
the removed ShaderProgram/OpenGL demo path. Both .shader fixtures contain actual
Rune stages and supported bindings. Window tests terminate automatically and
assert rendered pixels/lifecycle; PackerTests uses isolated temporary folders.
The old XML fixture remains an explicit rejection case, not a supported Rune asset.

The new editable-packing regression exposed missing serialization annotations
on RuneShaderDefinition. Its name, properties, bindings, passes and render targets
now round-trip through the existing asset serializer, using the same annotations
as SpirVShaderDefinition.

The ordinary full test-project build completed with exit 0, zero errors and
69 existing dependency/legacy warnings (artifacts/shader-migration-build.log).
The focused migration suite passed 14 tests with zero failures/skips, exit 0
(artifacts/shader-migration-focused.log).

The expanded rendering/Rune/packing/runtime suite then passed **133 tests,
zero failures and zero skips**, exit 0, including both WindowTest cases and
all five PackerTests. It ran through the ordinary built host with no source
exclusions (artifacts/shader-migration-regression.log and
artifacts/shader-migration-results/shader-migration.trx). The migration's native
validation logs contain no Error/Critical/VUID/SYNC-HAZARD entries.

No Compile Remove or CustomAfterMicrosoftCommonTargets is used by these runs.
The historical artifacts/render-validation.targets is now an empty Project,
so even old validation commands no longer exclude either test file.
Earlier stage tables above describe the original baseline and scoped runs.
This confirms normal compilation of the entire project; selected test execution
must still be distinguished from running every unrelated repository test.

Ordinary commands:

~~~powershell
dotnet build IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore
dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore --filter "FullyQualifiedName~PackerTests|FullyQualifiedName~WindowTest|FullyQualifiedName~PrecompiledShaderAssetTests|FullyQualifiedName~RuneShaderDefinitionTests"
~~~

Follow-up files:

~~~text
BifrostWrapper/Shaders/Rune/Syntax/RuneShaderDefinition.cs
IgdrasilProjectTests/IgdrasilProjectTests.csproj
IgdrasilProjectTests/Tests/Integration/WindowTest.cs
IgdrasilProjectTests/Tests/Unit/PackerTests.cs
IgdrasilProjectTests/Assets/test.shader
IgdrasilProjectTests/Assets/new_test.shader
~~~

## Acceptance criteria

PASS below requires executed GPU/CPU assertions, not source inspection alone.

| Criterion | Status | Executed evidence |
| --- | --- | --- |
| Material/pipeline equivalent geometry, placement and depth | PASS | Direct reference vs pipeline RGBA8 color/depth encoding, per-channel tolerance 1/255 |
| Independent transforms for multiple objects | PASS | Translated overlapping objects, nonidentity camera, two visible colors |
| Correct object identity/mesh mode and direct compatibility | PASS | Expected per-object ID shader checks plus existing integer ID/instancing/MSAA tests |
| Multiple objects using one pipeline | PASS | Two transformed objects in one geometry callback |
| Different compatible pipelines | PASS | Shared geometry batch and separate Clear→Load geometry passes |
| Reversed entity submission gives identical opaque image | PASS | Same-size ECS frames with reversed entity list; full image equality |
| Reversed pipeline submissions give identical image | PASS | Both submission orders compared to direct reference |
| Fullscreen once per camera/effect | PASS | PassExecuted counters, two objects and two effects |
| Fullscreen once per object when explicitly requested | PASS | Object-scoped fullscreen with two object callbacks, exactly two invocations |
| Deterministic scheduling and equal priorities | PASS | Ordered qualified keys independent of input map ordering |
| Dependencies override priority/submission order | PASS | Negative-order consumer follows both shared writers |
| Invalid dependencies/cycles | PASS | Missing/local/self/cross-invocation cycle rejection tests |
| Geometry batches accumulate | PASS | Shared target result matches direct reference |
| Color/depth/stencil preserved by Load/Store | PASS | Shared Clear→Load, existing stencil/MRT/depth readback scenarios |
| Explicit Clear and discarded contents handled | PASS | Existing load-before-store/cancel/discard checks and readback |
| Targets resize, including half resolution | PASS | Repeated dimension changes, actual extents and input-size queries |
| Maximize, minimize/restore and swapchain recreation | PASS | Acquired-window resize scenario renders after restoration |
| No stale descriptors during replacement | PASS | Repeated resize, dispose-before-Present and six frames without intervening readback |
| Imported target ownership | PASS | Borrowed target remains usable after pipeline Dispose; queued frame presents |
| Objects use ordinary materials with SSR independent | PASS | Actual Workbench diffuse/SSR GPU scenario, direct material plus geometry pipeline |
| Scene color/depth include all compatible opaque objects | PASS | Two mesh types/materials contribute distinct expected output regions |
| Two sequential effects preserve order and results | PASS | Deterministic red/green/blue transformations, pixel assertions |
| Standalone combined pipelines remain functional | PASS | Existing automatic pass/depth/compute pipelines and direct/pipeline scenario |
| One-texel UV offsets without fixed sizes | PASS | Color/depth/ID/named-sampler dimensions and inverse-size GPU checks |
| Shader dimensions survive resize/scale | PASS | Vertex/Fragment/Compute oracle vectors, precompiled variant and resize scenarios |
| Existing shader compilation/execution | PASS | Existing Rune/compiler/Forge integration regression |
| Uniform layout matches all affected definitions | PASS | Native static_assert, actual SPIR-V offsets 0/240/368/384, VS/FS/compute GPU output |
| Fragment FrameUniforms visibility | PASS | Raw binding0 fragment reads compare native projection against automatic matrices |
| Geometry→fullscreen color/depth sampling | PASS | Actual readback and synchronization validation enabled |
| Sequential graphics/compute/transfer/presentation | PASS | Existing compute/ID/readback/presentation tests plus new chain |
| Resource recreation has no observed lifetime violations | PASS | Captured validation logs, in-flight replacement and dispose-before-Present |
| Default complete test-host build | PASS | Ordinary build exit 0 after Rune migration; both files included |
| GPU geometry/fullscreen/compute/frame timestamp durations | PASS | Timestamp follow-up: Intel/NVIDIA and Linux/lavapipe, per-slot deferred queries |

Minimize validation requests minimization and accepts either suspension or a
valid cancellable acquired frame as allowed by the window system, then verifies
restoration. It does not assert compositor-specific timing or suspension behavior.
No tests certify arbitrary drivers/platforms not exercised here.

## Vulkan validation output

ForgeContext.CreateVulkan(true) enables VK_LAYER_KHRONOS_validation and
synchronization validation. Captured raw logs are under artifacts/:
render-validation-final-intel.log, render-validation-latest-intel.log,
render-validation-final-nvidia.log, render-validation-linux.log and
render-validation-latest-linux.log. Final SSR logs are render-validation-ssr-final.log
and render-validation-ssr-linux.log. TRX files are in render-final-results/
and render-stage6-results/.

No Error/Critical, VUID or SYNC-HAZARD entries were observed in these captured
new-scenario logs. Warnings about vertex attributes not consumed by minimal test
shaders remain in the logs and were not suppressed. This is not a claim that
the run produced zero validation messages.

## Remaining boundaries

Camera effects use RGBA8 + Depth32FloatStencil8, single-sample scene/intermediate
targets, one selected camera and runtime-only non-owning registrations.
Direct materials and Window-target geometry-only pipelines enter this shared
scene. Combining a legacy geometry-plus-post pipeline with automatic camera
effects is rejected, rather than silently dropping other objects.
General Forge scheduling still supports explicit MRT/MSAA/ID/storage targets.

Cross-pipeline imported resources describe one production epoch; use separate
images for multiple versions. Conservative resource edges reject ambiguous
cross-pipeline ping-pong cycles. No arbitrary image feedback was introduced.
RuneProjection describes current output; depth from another camera/aspect
still requires the producer's matrix. InverseView is not a new builtin.

Workbench SSR now writes to a scene-sized Reflections target and a separate
Present pass scales color to the output, keeping SSR depth/projection aspects
aligned without altering the solver. GPU timestamps are implemented by the follow-up
described below. The ShaderProgram test-host compile blocker is resolved.

## Explicitly edited source/documentation files

Paths are relative to the engine root; the three ../SpaceExplorationProject
entries are the explicitly requested external RenderWorkbench example.
This inventory records this task's edits, not a Git-derived change list.
Generated binaries, object files, logs and TRX output are excluded.

~~~text
Bifrost/Bifrost/Forge/Frame.h
Bifrost/Bifrost/Forge/Frame.cpp
Bifrost/Bifrost/Interop/Forge/ForgeApi.h
Bifrost/Bifrost/Interop/Forge/ForgeApi.cpp
Bifrost/Bifrost/Forge/Detail/CameraUniforms.h
Bifrost/Bifrost/Forge/Detail/FrameUniforms.h
Bifrost/Bifrost/Forge/Detail/DeviceState.cpp
Bifrost/Bifrost/Forge/Detail/WindowStateRendering.cpp
Bifrost/Bifrost/Forge/Detail/WindowStateCompute.cpp
BifrostWrapper/Forge/ForgeObject.cs
BifrostWrapper/Forge/ForgeFrame.cs
BifrostWrapper/Forge/Interop/ForgeNative.cs
BifrostWrapper/Forge/ForgeRenderPipeline.cs
BifrostWrapper/Forge/ForgeRenderPipeline.Execution.cs
BifrostWrapper/Forge/ForgeRenderPipelinePlan.cs
BifrostWrapper/Forge/ForgePassOrdering.cs
BifrostWrapper/Forge/ForgeScheduledPass.cs
BifrostWrapper/Forge/ForgeRenderSubmission.cs
BifrostWrapper/Forge/ForgeRenderSchedule.cs
BifrostWrapper/Forge/ForgeRenderSchedulePlan.cs
BifrostWrapper/Forge/ForgeRenderResourceDependencies.cs
BifrostWrapper/Forge/ForgeParameterLayout.cs
BifrostWrapper/Primitives/Shaders/ShaderPassExecution.cs
BifrostWrapper/Primitives/Shaders/ShaderPassScope.cs
BifrostWrapper/Primitives/Shaders/ShaderRenderTargetDefinition.cs
BifrostWrapper/Shaders/Rune/Syntax/RuneShaderDefinition.Execution.cs
BifrostWrapper/Shaders/Rune/Lowering/RuneSemanticToSlangLowerer.cs
IgdrasilRuntime/Engine/Rendering/SceneRenderer.cs
IgdrasilRuntime/Engine/Rendering/SceneRenderer.Effects.cs
IgdrasilRuntime/Engine/Rendering/SceneRenderTargets.cs
IgdrasilRuntime/Engine/Rendering/SceneRenderSnapshot.cs
IgdrasilRuntime/Engine/Rendering/Components/SceneCamera.cs
IgdrasilRuntime/Engine/Runtime/ForgeGameLoopHost.cs
IgdrasilProjectBuilder/Editor/Tools/RuneShaderAssetImporter.cs
IgdrasilProjectBuilder/Editor/Tools/AssetBuildPipeline.cs
IgdrasilProjectTests/Tests/Integration/ForgeSceneExecutionScenario.cs
IgdrasilProjectTests/Tests/Integration/ForgeSceneExecutionIntegrationTests.cs
IgdrasilProjectTests/Tests/Integration/ForgeScenePostProcessScenario.cs
IgdrasilProjectTests/Tests/Integration/ForgeWindowResizeScenario.cs
IgdrasilProjectTests/Tests/Integration/ForgeValidationOutput.cs
IgdrasilProjectTests/Tests/Integration/ForgeAutomaticCameraScenario.cs
IgdrasilProjectTests/Tests/Integration/ForgeIdentityScenario.cs
IgdrasilProjectTests/Tests/Unit/ForgeBuiltinCompilationTests.cs
IgdrasilProjectTests/Tests/Unit/ForgeRenderScheduleTests.cs
IgdrasilProjectTests/Tests/Unit/ForgeAutomaticCameraTests.cs
BifrostWrapper/Docs/forge/index.md
BifrostWrapper/Docs/forge/automatic-passes/index.md
BifrostWrapper/Docs/forge/material-properties/index.md
BifrostWrapper/Docs/forge/compute-passes/index.md
BifrostWrapper/Docs/forge/scheduling/index.md
BifrostWrapper/Docs/rune/index.md
IgdrasilRuntime/Docs/index.md
IgdrasilRuntime/Docs/render-execution/index.md
IgdrasilRuntime/Docs/render-execution/validation/index.md
../SpaceExplorationProject/RenderWorkbench/RenderWorkbench.csproj
../SpaceExplorationProject/RenderWorkbench/RenderWorkbenchGameLoader.cs
../SpaceExplorationProject/RenderWorkbench/Shaders/ssr-effect.rune
~~~

Verification helpers live under artifacts/: render-validation.targets (retired empty project), render-clean-native.cmd, the existing
render-target-smoke project/program, and the task's Python transformation and
inventory helpers. Native outputs are Bifrost/bin/win-x64/Release/Bifrost.dll
and Bifrost/bin/linux-x64/Release/libBifrost.so. Build logs list compiler-generated
object/PDB outputs. No commits or history operations were performed.

## GPU timestamp profiling follow-up

GPU profiling is now implemented across Core, Vulkan, native Forge/C ABI and C#.
It is opt-in per window. Per-slot query pools reset/write on GPU and are harvested
only after nonblocking fence completion plus query availability, without WAIT.
Logical geometry sections retain the existing physical batching. Compute,
fullscreen, manual and implicit presentation passes all contribute timestamp pairs.
Snapshots include serial, pass order/kind, actual dimensions and coalesced count.
See the [profiling guide](../../../../BifrostWrapper/Docs/forge/gpu-profiling/).

### Windows

The final clean MSVC Release x64 build passed with zero errors and five existing
warnings (artifacts/gpu-profile-forge-native.log). The ordinary full managed test
host compiled without source exclusions as part of the profiling tests.

The focused suite passed **9 tests on Intel and 9 on NVIDIA**, zero failures/skips:
eight ABI/capability/result-copy cases and the actual Vulkan profiling scenario.
The scenario verifies nonzero frame/pass durations, UTF-8 labels, logical sections
inside a merged geometry batch, unchanged output pixels, mixed compute/fullscreen
order, actual resized target dimensions, pool growth and slot reuse, cancellation,
callback failure, default-off/toggle behavior, bounded coalescing and polling
completion without starting another frame. No GPU readback/wait is used to make
the queried profile ready; pixel equivalence readback occurs after harvesting.

Logs: artifacts/gpu-profile-intel.log, gpu-profile-nvidia.log and the corresponding
*-validation.log files. Neither validation log contains errors, VUIDs or sync hazards.

The expanded rendering/Rune/packing/runtime run returned **141 PASS, 1 FAIL, 0 SKIP**
(artifacts/gpu-profile-regression.log and gpu-profile-results/gpu-profile.trx).
That historical failure was WorkbenchDiffuseAndUnmodifiedSsrFragmentExecuteAsIndependentCameraEffect:
it required the removed combined RenderWorkbench/Shaders/ssr.rune fixture before
GPU work. The later scene-lighting follow-up, with developer approval, replaced
that obsolete comparison with actual independent diffuse/SSR GPU execution.
The test remains in the ordinary host, and no production shader was changed.
See the [current scene-lighting validation report](../../scene-lighting/validation/)
for the final expanded suite; the old combined fixture is no longer required.

### Linux

The CMake native build and existing smoke-harness publish passed
(artifacts/gpu-profile-linux-native.log, gpu-profile-linux-publish.log).
The same central ForgeGpuProfilingScenario passed under Debian Xvfb/lavapipe,
including the stronger duration/callback assertions, with zero Vulkan validation
errors (artifacts/gpu-profile-linux.log, gpu-profile-linux-validation.log).
This verifies software Vulkan on Linux; hardware validation was on Windows.

The existing native CPU suite also passed with two new checks in FrameTests.cpp:
unsignaled slot polling must not wait/reset fences, and timestamp delta conversion
must handle 36-bit and 64-bit wrap plus the device tick period. It was built from
the existing test/Core sources with g++ using artifacts/gpu-profile-native-tests.rsp;
logs are gpu-profile-native-tests-build.log and gpu-profile-native-tests.log.

The GPU interval excludes CPU recording/acquisition/presentation, and overlapping
pass intervals need not sum to frame time. Public polling introduces no completion
waits; the ordinary scheduler's existing BeginFrame synchronization is preserved.

## Scene lighting and PBR infrastructure follow-up

ECS directional/point/spot components and scene ambient now feed a shared
snapshot/SSBO contract. Rune exposes camera position/inverse view and lighting
built-ins through reserved set 1, while FrameUniforms and set 0 remain compatible.
Material black/neutral-normal defaults and explicit asset color spaces build on
the existing eight samplers. SceneCamera.SceneColorFormat opts into HDR scene and
effect ping-pong targets without changing the LDR default.

The dedicated RenderWorkbench lighting scene uses 25 independent materials and
four light sources. Windows/Linux actual GPU data/pixel checks, native/managed
builds, acceptance statuses and logs are recorded in the
[scene-lighting report](../../scene-lighting/validation/).
