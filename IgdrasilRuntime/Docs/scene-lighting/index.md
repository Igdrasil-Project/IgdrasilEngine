---
title: ECS lighting, snapshots и Lighting Workbench
order: 6
category: Guides
tags: [ecs, lighting, scene, snapshot, pbr]
related-api:
  - IgdrasilEngine.Engine.Rendering.Components.DirectionalLight
  - IgdrasilEngine.Engine.Rendering.Components.PointLight
  - IgdrasilEngine.Engine.Rendering.Components.SpotLight
  - IgdrasilEngine.Engine.Rendering.SceneLightingSnapshot
  - IgdrasilEngine.Engine.SceneManagement.SceneEnvironment
---

## Создание источников

~~~csharp
using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Rendering.Components;
using IgdrasilEngine.Engine.SceneManagement;
using IgdrasilEngine.Engine.Transformables;

var scene = new Scene();
scene.Environment.AmbientColor = new(.1f, .15f, .2f);
scene.Environment.AmbientIntensity = .2f;

var sun = new Entity();
sun.AddComponent(new FTransform3D()); // local -Z — направление движения света
sun.AddComponent(new DirectionalLight { Color = new(1, 1, 1), Intensity = 1 });
scene.Entities.Add(sun);

var lamp = new Entity();
lamp.AddComponent(new FTransform3D { Position = new(2, 3, 4) });
var point = new PointLight { Color = new(1, .1f, .05f), Intensity = 4, Range = 10 };
lamp.AddComponent(point);
scene.Entities.Add(lamp);

var projector = new Entity();
projector.AddComponent(new FTransform3D { Position = new(0, 3, 4) });
var spot = new SpotLight { Color = new(.2f, .3f, 1), Intensity = 6, Range = 15 };
spot.SetAngles(.25f, .6f); // radians, HALF cone angles
projector.AddComponent(spot);
scene.Entities.Add(projector);
~~~

Добавьте SceneCamera на entity с FTransform3D и зарегистрируйте сцену через
обычный SceneManager. Без активной камеры SceneRenderer сохраняет прежний
clear-only режим. Для одного источника на entity используйте соответствующий
light component; типы могут сосуществовать в сцене.

SceneLight предоставляет Color (finite nonnegative linear RGB), Intensity
(finite >= 0), Enabled. PointLight и SpotLight добавляют Range (finite > 0).
Inactive entity и Enabled=false исключаются из capture.

Directional и spot используют нормализованный world -Z axis трансформа entity,
включая родительское вращение/масштаб. Translation не применяется к direction.
Point и spot берут позицию из world matrix. Range задаётся в rendering world units,
не умножается автоматически на Scale. Directional не имеет range attenuation.

InnerAngle/OuterAngle — **половинные** углы конуса в радианах:
0 <= inner <= outer < pi/2, outer > 0. На GPU передаются cos(inner), cos(outer).
SetAngles изменяет пару атомарно; setters также проверяют допустимость пары.
Backing fields сериализуются вместе с компонентом, поэтому допустимые пары
выше исходных defaults не зависят от порядка вызова property setters при загрузке.

## Snapshot, координаты и threading

SceneRenderer.Capture проходит сцену один раз и собирает SceneLightingSnapshot
в том же обходе, что object transforms и камеры. Он содержит AmbientColor,
AmbientIntensity и ActiveLights (ReadOnlyMemory<ForgeLightData>). Данные не
ссылаются на изменяемые поля ECS-компонентов. Поздние изменения компонентов
не меняют уже захваченный свет. Добавление, удаление, движение и Enabled
отражаются в следующем snapshot. Свет не собирается заново для каждого материала.

GameApplication сначала ждёт ECS task barrier, выполняет owner-thread queue и
AfterUpdate, затем вызывает rendering. Сохраняйте это правило и при ручном
Capture: не меняйте scene collections/transforms/light properties конкурентно
с обходом. Из workers используйте GameApplication.Post или завершайте работу
до rendering barrier. Новая система не вводит отдельную блокировку поверх ECS.

Draw автоматически передаёт snapshot в ForgeFrame.SetLighting перед schedule.
Вызовы нескольких сцен/камер в одном frame сохраняют свои pass snapshots;
буферы разделяются между материалами, а не принадлежат конкретному материалу.
Камера по-прежнему выбирается по Priority. Для нескольких камер вызывайте
Draw отдельно с соответствующим выбранным видом/сценой и destination.

SceneCamera.SceneColorFormat выбирает линейный Rgba8, Rgba16Float или Rgba32Float
для renderer-owned scene/effect ping-pong targets. Default остаётся Rgba8.
Для HDR через camera effects установите HDR format и объявите совпадающие
ColorFormats у External Scene/Previous в Rune. Смена формата пересоздаёт цели
вместе; renderer не добавляет tone mapping.

По умолчанию используются world coordinates, как model matrices. Если приложение
уже преобразует данные в camera-relative coordinates, одинаковый rebase требуется
для lights, моделей и camera view. SceneRenderer не вычитает абсолютную позицию
камеры дополнительно. В shader-visible camera-relative мире камера может быть
(0,0,0). Направления остаются translation-free.

## LightingTestScene в RenderWorkbench

В RenderWorkbench добавлен отдельный LightingTestScene.cs. Он не меняет
RenderWorkbenchGameLoader или существующую SSR-сцену. Создайте тестовую сцену
из обработчика OnLoad после регистрации примитивов:

~~~csharp
MeshPrimitives.RegisterAll();
lighting = new LightingTestScene(Igdrasil.Graphics, Igdrasil.Assets!, compiler);
SceneManager.Add("Lighting", lighting.Scene);
SceneManager.Load("Lighting");
~~~

Сохраните lighting в поле и вызовите Dispose после переключения/выгрузки сцены,
пока контекст жив. Registry продолжает владеть mesh primitives; LightingTestScene
владеет только своими материалами.

Сцена содержит нейтральное окружение, белый directional, красный и синий point,
spot, ambient и 5x5 spheres. Roughness по столбцам: .05, .25, .5, .75, 1;
metallic по строкам: 0, .25, .5, .75, 1. Все 25 материалов — отдельные CreateMaterial
с собственными MaterialId, scalar values и texture values. Их можно менять через
Materials; источники доступны через Lights. Пример:

~~~csharp
lighting.Materials[0].SetFloat("RoughnessFactor", .15f);
lighting.Materials[1].SetFloat("RoughnessFactor", .8f);
lighting.Lights[1].Intensity = 3;
~~~

Без дополнительного аргумента используется отдельно именованный Rune shader
LightingInfrastructureDiagnostic из константы DiagnosticSource: он визуализирует
roughness, metallic и light count, не содержит lighting equations/BRDF. Для
production Lit передайте уже загруженный IShaderDefinitionSource четвёртым
аргументом конструктора. Его Properties должны соответствовать описанному
[контракту материалов](../../../BifrostWrapper/Docs/forge/scene-lighting/).
Файл Lit не генерируется и не переписывается; автоматического переключения
обычного Workbench loader на диагностическую сцену нет.

## Аудит существующей инфраструктуры

| Возможность | Результат аудита и использование |
|---|---|
| Uniform и storage buffers | Уже есть в native Core, включая memory flush и descriptors |
| Arbitrary resource binding | Native Core поддерживает custom layouts; Forge имеет фиксированный engine layout |
| Несколько sampled textures | Уже есть восемь независимых Rune Properties samplers |
| Fragment scene resources | Добавлен отдельный reserved set 1, общий для geometry programs |
| Camera matrices | RuneView/Projection/InverseProjection уже были; добавлены InverseView и CameraPosition |
| Texture formats/color space | RGBA8 UNORM/sRGB upload и RGBA16F/32F targets уже были; переиспользованы |
| Pass scheduling | Сохранены standalone pipelines, schedules, geometry batching и camera effects |
| ECS synchronization | Сохранён owner-thread render после await task barrier |
| Tangent attributes | Native custom layouts есть; fixed ForgeVertex tangent не имеет, расширение отложено |

Shader preamble и binary FrameUniforms не ломают старые материалы. Диагностические
программы проверяют ресурсы через image readback; production PBR shader, shadows,
deferred/clustered/tiled lighting и tone mapping не входят в реализацию.

[Shader/GPU контракт, color spaces и HDR](../../../BifrostWrapper/Docs/forge/scene-lighting/) ·
[Архитектура rendering](../render-execution/) · [Отчёт проверок](./validation/).

Код и документация подготовлены с помощью ИИ.
