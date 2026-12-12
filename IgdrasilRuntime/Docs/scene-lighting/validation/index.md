---
title: Scene lighting — выполненные проверки
order: 1
category: Validation
tags: [lighting, validation, vulkan, pbr]
---

Проверки выполнены на текущем working tree без history/diff/commit операций.
Production Lit shader и SSR sources не записывались. Из внешнего RenderWorkbench
добавлен только новый LightingTestScene.cs; существующий loader не менялся.
Диагностические shaders проверяют данные и не содержат production lighting/BRDF.

## Сборки и запуски

| Проверка | Статус | Выполненный результат / artifacts log |
|---|---|---|
| Этап 1: ECS lights + snapshot | PASS | lighting-stage1.log: 3 tests, затем расширены rotation/serialization |
| Этап 2: managed parameters/built-ins | PASS | Ошибка общего assertion про static const сужена до material constants; последующие suites проходят |
| Native Windows clean Release x64 + final incremental | PASS | lighting-stage3-native.log: clean exit 0, 5 existing warnings; lighting-final-native-build.log: final exit 0, 0 warnings |
| Native Linux CMake | PASS | lighting-final-linux-native.log: final exit 0, existing properties.h warning |
| Shader/native ABI | PASS | lighting-stage3-compile.log: 17 PASS, actual fragment/compute SPIR-V; поздний focused suite включает то же |
| Нет scene descriptors у старых shaders | PASS | lighting-unused-resource-tests.log: 2 PASS, actual SPIR-V inspected |
| Финальный Intel focused + HDR camera/LDR regression | PASS | lighting-hdr-camera-intel.log: 8 PASS, 0 FAIL/SKIP |
| Финальный NVIDIA focused + HDR camera/LDR regression | PASS | lighting-hdr-camera-nvidia.log: 8 PASS, 0 FAIL/SKIP |
| Native CPU suite + light ABI | PASS | lighting-native-tests-build.log, lighting-native-tests.log: exit 0 |
| Linux publish + final lighting GPU scenario | PASS | lighting-final-linux-publish.log, lighting-final-lighting-linux.log: exit 0 |
| Workbench project Release build | PASS | lighting-workbench-project.log: exit 0, 0 warnings/errors |
| Workbench Intel: настоящие primitives, 25 материалов, 4 lights | PASS | lighting-workbench-run.log: 3 frames, all 25 sphere-center pixels asserted |
| Workbench Linux: та же сцена | PASS | lighting-final-lighting-workbench-linux.log: same 3-frame/pixel assertions |
| Текущие diffuse/SSR Workbench shaders | PASS | lighting-ssr.log: existing Workbench GPU scenario exit 0, no source changes |
| Обновлённый SSR integration test | PASS | lighting-ssr-final-test.log: 1 PASS, actual diffuse + independent SSR effect |
| Финальная общая rendering/Rune/packing/runtime suite | PASS | lighting-final-regression.log, lighting-results/lighting-final.trx: **149 PASS, 0 FAIL, 0 SKIP**, exit 0 |
| Linux hardware GPU | NOT EXECUTED | Linux uses Xvfb/lavapipe; physical Intel/NVIDIA runs are Windows |
| Production Lit/PBR shader | NOT EXECUTED | Deliberately developer-owned, outside task scope |

С согласия разработчика obsolete comparison с объединённым diffuse/SSR ассетом
ssr.rune удалён. Сохранён и переименован meaningful GPU integration test:
WorkbenchDiffuseAndSsrExecuteAsIndependentGeometryAndCameraEffect. Он компилирует
и исполняет нынешние diffuse.rune и ssr-effect.rune через существующий scenario
с readback/lifecycle/pass-count assertions. Production shaders и SSR solver не
менялись. Тест не исключался из обычного проекта; восстановление combined shader
не требуется текущей архитектуре.

Для всех перечисленных GPU runs проверены *-validation.log: **0 Error/Critical,
0 VUID, 0 SYNC-HAZARD**. Несколько сообщений про неиспользуемые vertex attributes
остались warnings. Validation/synchronization validation не подавлялись.

Unused-resource test и opt-in SceneCamera.SceneColorFormat проверены финальными
focused suites выше. GPU scenario проверяет RGBA16F и RGBA32F через scene target,
первый passthrough effect в HDR ping-pong target и второй нормализующий readback
effect в LDR output. Новая полнота также проверена в финальном Linux run.
Финальная native правка ограничивает host→shader barrier ComputeShader stage
только кадрами, действительно использующими compute lighting. Lighting и GPU
profiling integration scenarios затем прошли по 2 tests на Intel/NVIDIA
(lighting-barrier-Intel.log, lighting-barrier-NVIDIA.log), lighting scenario также
прошёл на Linux (lighting-barrier-linux.log), без validation errors. Физическая
graphics-only queue не была доступна для отдельного аппаратного прогона.

## Критерии ECS и snapshot

| Критерий | Статус | Evidence |
|---|---|---|
| Создание всех light entities через существующий ECS API | PASS | SceneLightingTests и настоящая Workbench сцена |
| World positions и направления из transform | PASS | Parent translation, nonuniform scale, rotation -Z→-X CPU assertions; ECS→GPU model/light position oracle |
| Disabled light/entity исключаются | PASS | CPU Enabled/IsActive; GPU disable point light changes count/output |
| Несколько типов сосуществуют | PASS | Directional + два point + spot в Workbench; count=4 readback |
| Существующий ECS совместим | PASS | GameApplication/lifecycle, scene/schedule tests в общей suite проходят |
| Свет собирается независимо от материалов | PASS | Single Capture traversal; 25 independent materials share one captured scene in Workbench |
| Движение/изменения обновляют snapshot | PASS | CPU moved transform; GPU position/intensity/direction/color updates across slot reuse |
| Удаление уменьшает active count | PASS | CPU entity removal, inactive/disabled cases; GPU counts 33→1→0 |
| Разные камеры получают согласованные данные | PASS | Two views with distinct inverse camera positions in one submission; two lighting captures in one submission |
| Нет нового ECS data race | PASS | Existing await task barrier retained; Capture uses value copies and is documented owner-thread/no-concurrent-writes; lifecycle regressions |

Concurrent mutation of scene collections during manual Capture is unsupported,
как и раньше; отдельного stress-run нарушающего этот contract не выполнялось.

## Критерии GPU light contract и resources

| Критерий | Статус | Evidence |
|---|---|---|
| Size/stride 64, offsets 0/16/32/48 | PASS | Explicit managed ABI tests, native static_assert/runtime suite, actual SPIR-V array stride/member offsets |
| Managed/native/shader layouts совпадают | PASS | Distinct multi-entry values read in fragment, including xyz/range/direction/type/RGB/intensity/cosines |
| Все типы, стабильные IDs 0/1/2 | PASS | Direction/type readback and uint constant diagnostic |
| Spot half-angle cosines и deterministic unused values | PASS | CPU/native validation, GPU cosine/range readback; component serialization round-trip |
| Fragment читает несколько entries | PASS | Active counts 0,1,3,33,1,0,17; reading the last entry |
| Свет разделяется между object draws | PASS | Snapshot-key upload deduplication inspected; actual 25-material scene and correct rendered count |
| Dynamic capacity/active count различаются | PASS | Exceeds initial 8, shrinks to zero, grows again, slots reused |
| Zero-light scenes | PASS | Dummy buffer + count=0, deterministic ambient output |
| Нет synchronization/lifetime ошибок при update | PASS | Intel/NVIDIA/lavapipe validation, changed captures/cameras within one frame |
| Нет новых device idle в light update/growth | PASS | Upload path inspected: Map/Flush + host→shader barriers; retired geometric buffers are not destroyed during update |
| Storage-buffer limits и overflow явные | PASS | Native validates min(65536,maxStorageBufferRange/64) before capture, no truncation; ordinary capacity growth executed |
| Шейдеры без света работают | PASS | Compiled modules have no set1 declarations; old layout selected; existing rendering suite and profiling checks pass |

Exhausting the device allocation budget or exercising all 65536 entries was
**NOT EXECUTED**; the explicit limit check is inspected, not a claimed GPU stress test.

## Критерии shader interface и материалов

| Критерий | Статус | Evidence |
|---|---|---|
| RuneLights/RuneLightCount доступны Fragment | PASS | Multiple-entry/zero/dynamic diagnostic GPU output |
| Позиции, направления, цвет/intensity/cosines доступны | PASS | Modes 0/1/2/16/17 of ForgeLightingScenario |
| Ambient и камера доступны | PASS | Ambient RGB*intensity, two camera positions, inverse view identity oracles |
| Projection/InverseProjection/View совместимы | PASS | Actual old SPIR-V layout checks + matrix identity GPU checks, unchanged FrameUniforms 400 |
| Scene resources работают в Compute | PASS | Compute lighting shader writes count/color/camera/ambient into storage image |
| Camera-relative inputs согласованы | PASS | Explicit rebased model/light and zero camera GPU oracle; engine does not add an extra implicit rebase |
| Все шесть textures доступны одновременно | PASS | Six distinct sampled bindings in one shader, sequential per-property readback |
| Material instances независимы | PASS | Different scalar/texture values, queued snapshots survive mutation; 25 independent Workbench IDs and pixels |
| Defaults без explicit assignments | PASS | White/black/neutral-normal pixels asserted; context-wide defaults reject Update |
| Single-texture legacy materials | PASS | Existing WindowTest, material/property, automatic, scene/effect regression cases |
| Descriptor binding collisions отсутствуют | PASS | Set0 unchanged, reserved set1, real SPIR-V validation, 0 Vulkan validation errors |
| Explicit asset loading color-space selection | PASS | Same PNG loaded twice as sRGB/linear; registered formats checked and sampled through material |
| Hardware sRGB decode, data linear | PASS | Same bytes (128,64,192) sampled to expected (55,13,134) vs (128,64,192) |
| HDR >1 сохраняется | PASS | RGBA16F and RGBA32F values (2.5,4,8), explicit targets and scene→HDR effect→LDR effect chain, normalized readback |
| Существующий LDR не меняется | PASS | Defaults remain RGBA8; old shader/pipeline/render-target suites pass |
| Нет implicit double gamma | PASS | Explicit sRGB/data GPU oracle; no added shader gamma/tone mapping pass; swapchain policy inspected |

## Критерии Workbench и optional tangent audit

| Критерий | Статус | Evidence |
|---|---|---|
| Все light types созданы и параметры изменяемы | PASS | Public Lights collection, runtime scene capture and live GPU updates |
| 25 независимых материалов | PASS | MaterialId distinct count and all grid-center pixels, Windows and Linux |
| Existing primitives render | PASS | Actual Workbench sphere mesh reused, six existing primitives registered/uploaded without changing generators |
| Production Lit можно передать без нового resource API | PASS | Constructor accepts IShaderDefinitionSource; diagnostic uses the same complete property/builtin contract |
| Actual developer Lit rendering/BRDF correctness | NOT EXECUTED | Shader remains developer-owned |
| Existing SSR scene остаётся доступной | PASS | Existing loader and shaders untouched; current SSR effect GPU run passes |
| Custom vertex layouts/tangent audit | PASS | Native custom layout support inspected; ForgeVertex position/UV/normal remains 32 bytes |
| Tangent generation / Forge tangent attribute | NOT EXECUTED | Optional extension deliberately deferred; derivative reconstruction remains shader-owned |

## Воспроизведение

Вначале установите IGDRASIL_TEST_SLANGC, при необходимости
IGDRASIL_TEST_VULKAN_DEVICE и включите используемый Vulkan display/validation.

~~~powershell
dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore --filter "FullyQualifiedName~SceneLightingTests|FullyQualifiedName~ForgeLightingCompilationTests|FullyQualifiedName~ForgeLightingIntegrationTests"
dotnet build ../SpaceExplorationProject/RenderWorkbench/RenderWorkbench.csproj -c Release --no-restore
~~~

Native build scripts и существующий render-target-smoke harness находятся в
artifacts/. Harness связывает те же central integration scenario sources; новый
test framework не создавался. lighting-workbench mode связывает отдельно
проверенную новую сцену и настоящий MeshPrimitives.cs, выполняет три кадра и
проверяет все 25 spheres через offscreen readback. Native CPU suite использует
существующие Bifrost/Tests sources, не отдельную реализацию под тест.

Изменённые группы: SceneEnvironment; SceneLight/DirectionalLight/PointLight/
SpotLight; SceneLightingSnapshot/SceneRenderer; ForgeLightData/ForgeFrame;
native LightData/SceneUniforms/per-slot resources; separate scene pipeline layouts;
Rune preamble/Engine aliases; context default textures/asset loading; tests/docs.
FrameUniforms, ForgeVertex, production Lit и SSR solver не изменены.

Код и документация подготовлены с помощью ИИ.
