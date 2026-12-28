---
title: Scene lighting и PBR material infrastructure
order: 10
category: Guides
tags: [forge, rune, lighting, pbr, textures, srgb, hdr]
related-api:
  - IgdrasilEngine.Engine.Bifrost.Forge.ForgeLightData
  - IgdrasilEngine.Engine.Bifrost.Forge.ForgeFrame
  - IgdrasilEngine.Engine.Bifrost.Forge.ForgeContext
---

Это инфраструктура forward rendering. BRDF, оценку материала, normal reconstruction,
освещение и tone mapping реализует автор шейдера. Движок передаёт источники,
окружение, камеру, параметры и текстуры. Production Lit и SSR solver не изменяются.

## Контракт Rune

Во всех Forge Rune stages доступны прежние RuneView, RuneProjection,
RuneInverseProjection и следующие объявления:

~~~hlsl
struct RuneLightData
{
    float4 positionRange;
    float4 directionType;
    float4 colorIntensity;
    float4 parameters;
};
StructuredBuffer<RuneLightData> RuneLights;
uint RuneLightCount;
static const uint RuneLightDirectional = 0;
static const uint RuneLightPoint = 1;
static const uint RuneLightSpot = 2;
float3 RuneCameraPosition;
float3 RuneAmbientColor;
float RuneAmbientIntensity;
float4x4 RuneView;
float4x4 RuneInverseView;
float4x4 RuneProjection;
float4x4 RuneInverseProjection;
~~~

Это справочная форма; повторно объявлять эти ресурсы в Rune-коде не нужно.
Сравнение типа: uint(light.directionType.w) == RuneLightPoint. Индексировать
RuneLights следует только при index < RuneLightCount.

| Поле | Offset | Размер | Смысл |
|---|---:|---:|---|
| positionRange | 0 | 16 | xyz — позиция, w — range; всё нули у directional |
| directionType | 16 | 16 | xyz — нормализованное направление движения света; w — 0/1/2 |
| colorIntensity | 32 | 16 | xyz — linear RGB, w — неотрицательная intensity |
| parameters | 48 | 16 | xy — cos(inner half-angle), cos(outer half-angle); zw — нули |

Размер/stride равен 64 байтам. Managed ForgeLightData использует explicit layout,
native LightData — alignas(16) и static_assert offsets. Неиспользуемые параметры
равны нулю, в том числе направление point light. Для directional surface-to-light
vector равен **минус** directionType.xyz. Для spot направление идёт от источника
к освещаемой области. Ambient передаётся отдельно и не входит в RuneLightCount.

## Ресурсы и совместимость

Дескрипторы сцены зарезервированы в **set 1**: binding 0 — storage buffer со светом,
binding 1 — uniform buffer сцены/камеры. Они видимы Vertex, Fragment и Compute.
Set 0 bindings 0..14 и прежний FrameUniforms размером 400 байт не изменены.
Не занимайте set 1 вручную. Forge Bindings остаются алиасами поддерживаемых
свойств/built-ins; произвольные descriptors доступны через native Core API.

Отдельный scene UBO занимает 112 байт: inverseView columns 0..63, cameraPosition
64..79, ambient RGB/intensity 80..95, uint4 lightCount 96..111 (count.x).
Семантические матрицы используют column vectors, как существующие built-ins.
Bindings Engine могут создавать алиасы для InverseView, CameraPosition,
AmbientColor, AmbientIntensity и LightCount наряду с прежними camera bindings.

Slang удаляет неиспользуемые ресурсы. Native проверяет set 1 в итоговом SPIR-V,
включая precompiled artifacts, и выбирает layout с ресурсами сцены только для
использующих их программ. Остальные программы сохраняют прежний layout set 0
и не требуют lighting buffers или invertible scene camera.

## Frame API и lifetime

Для ручного rendering вызовите SetLighting **перед** BeginPass/Dispatch:

~~~csharp
ForgeLightData[] lights =
[
    new()
    {
        PositionRange = new(2, 3, 4, 10),
        DirectionType = new(0, 0, 0, 1),
        ColorIntensity = new(1, .2f, .1f, 4),
        Parameters = new(0, 0, 0, 0)
    }
];
frame.SetLighting(lights, new(.1f, .1f, .1f), .2f);
frame.SetView(view);
frame.BeginPass(target);
frame.Draw(mesh, material, model);
frame.EndPass();
~~~

SceneRenderer делает это автоматически из SceneRenderSnapshot.Lighting.
SetLighting копирует данные один раз для последующих проходов. Уже записанные
проходы сохраняют предыдущие данные. Внутри active graphics pass обновлять свет
нельзя; для implicit window draws свет задаётся до первого Draw. Отсутствие
SetLighting означает ноль источников и ambient intensity 0.

Буферы принадлежат window frame slots. Один снимок света загружается один раз
на slot capture и разделяется всеми его материалами/объектами и проходами;
camera/ambient UBO выделяется на проход, не на mesh. Другой snapshot или camera
в том же кадре получает самостоятельные данные. Обновляются только ресурсы слота,
submission которого уже завершена по обычной синхронизации scheduler.

Начальная ёмкость — 8 lights, далее геометрический рост. Active count независим
от capacity; ноль источников использует инициализированную dummy entry при count=0.
Лимит — min(65536, maxStorageBufferRange / 64), превышение вызывает исключение,
источники не отбрасываются. Обычный upload/рост света не вызывает device idle.
Из-за существующей idle-on-release политики Bifrost старые геометрические ёмкости
сохраняются до Close; суммарный старый префикс ограничен геометрической суммой.
Обычные resize/создание targets и shutdown сохраняют собственную синхронизацию.

View должен быть обратимым при использовании scene built-ins. Позиция камеры
вычисляется из inverse view. SceneRenderer передаёт world transforms: camera,
модели и lights используют одинаковое пространство. Автоматического rebasing
в SceneRenderer нет. Если приложение подаёт camera-relative transforms, оно должно
одинаково rebasing-овать lights и модели, а view должен соответствовать этой
системе; тогда RuneCameraPosition может быть нулём. Направления не транслируются.

## Шесть текстур и независимые материалы

~~~text
Properties
{
    Texture2D Albedo = "white"
    Texture2D Normal = "normal"
    Texture2D Roughness = "white"
    Texture2D Metallic = "black"
    Texture2D Occlusion = "white"
    Texture2D Emission = "black"
    Vector4 Tint = (1, 1, 1, 1)
    Float NormalStrength = 1
    Float RoughnessFactor = 1
    Float MetallicFactor = 1
    Float OcclusionStrength = 1
    Float EmissionIntensity = 1
}
~~~

Порядок Texture2D задаёт независимые combined image/sampler bindings 4..11 и 17..24 set 0,
максимум шестнадцать. В приведённом порядке шесть текстур занимают bindings 4..9.
Чтение в Slang: Albedo.SampleLevel(uv, 0). Собственный SamplerState для этих
combined samplers не объявляется. Scalar/vector/matrix Properties идут в прежний
numeric buffer binding 3, по прежним правилам 16-byte slots.

White = (255,255,255,255), black = (0,0,0,255), normal = (128,128,255,255).
Это линейные RGBA8 defaults. Unassigned white использует прежний native fallback;
black/normal автоматически разрешаются из context cache перед первым исполнением.
Для них LoadTextures не вызывает asset resolver. Другие paths разрешаются прежним
LoadTextures. UIntTexture2D по-прежнему требует явной unsigned texture.

GetDefaultTexture("normal") возвращает отдельный disposable retained handle
общей read-only текстуры; Update запрещён, чтобы не менять fallback других
материалов. Explicit SetTexture(name, null) сохраняет прежний смысл — белый
fallback, даже если default свойства normal/black. Для своего изменяемого
изображения используйте CreateTexture.

~~~csharp
var description = compiler.Compile(definition, "Lit");
using var a = context.CreateMaterial(description);
using var b = context.CreateMaterial(description);
a.SetFloat("RoughnessFactor", .2f);
b.SetFloat("RoughnessFactor", .8f);
var albedo = assets.LoadTexture("Albedo", albedoPath, context, srgb: true);
var normal = assets.LoadTexture("Normal", normalPath, context, srgb: false);
a.SetTexture("Albedo", albedo);
a.SetTexture("Normal", normal);
// b сохраняет свои значения и defaults. Texture handles здесь принадлежат assets.
~~~

CreateMaterial каждый раз создаёт независимый экземпляр параметров и MaterialId,
при этом native shader program/pipeline может безопасно разделяться. Повторный
GetMaterial/использование той же ссылки не создаёт экземпляр. Draw сохраняет
параметры/текстуры на момент записи; последующие изменения не меняют старый Draw.

## Color space, HDR и presentation

CreateTexture(width,height,rgba,srgb:true) использует hardware sRGB decode;
srgb:false сохраняет линейные значения. Существующий default true сохранён.
ForgeAssetCache.LoadTexture(key,path,context,srgb) требует явный выбор:

| Карта | srgb |
|---|---|
| Albedo, Emission из обычных color images | true |
| Normal, Roughness, Metallic, Occlusion | false |

Имя файла не определяет color space. sRGB image sampler уже возвращает linear RGB;
дополнительное decode в Lit привело бы к двойной коррекции. Light colors и ambient
также linear; intensity не ограничивается единицей.

Rgba16Float и Rgba32Float render targets уже поддерживались. Выбирайте их явно
через ForgeRenderTargetOptions.ColorFormat либо Rune ColorFormats. Они сохраняют
значения выше 1.0, поддерживают последующее sampling; существующий LDR default
Rgba8 не меняется. Storage требует single-sample linear format.

Для внутренних scene/ping-pong targets camera effects явно задайте
SceneCamera.SceneColorFormat = ForgeRenderTargetColorFormat.Rgba16Float
(либо Rgba32Float). По умолчанию остаётся Rgba8. Внешние Scene/Previous imports
в Rune effects должны объявлять тот же ColorFormats. Это сохраняет HDR между
геометрией и последовательными эффектами; последнему effect принадлежит преобразование
в допустимый диапазон final output. При rendering без camera effects формат
задаётся explicit destination target, а window использует свой swapchain format.

Swapchain предпочитает B8G8R8A8Srgb + SrgbNonlinear. При таком image format запись
linear RGB преобразуется в sRGB аппаратно. Если surface предоставляет только
другой формат, fallback берётся из поддерживаемых surface formats; приложение
должно учитывать его encoding. ColorSpace сам по себе не заменяет sRGB image
format. Глобального gamma shader или tone mapping не добавлено. Автор может
сохранить linear HDR scene и выполнить отдельный tone-mapping effect до window.

ForgeVertex остаётся 32-байтным position/UV/normal, без tangent. Native Core
поддерживает custom vertex layouts, Forge использует фиксированный layout;
instance attributes 3..9 уже заняты. Optional float4 tangent с handedness w
отложен; существующие meshes не требуют регенерации. Derivative reconstruction
можно реализовать внутри Lit самостоятельно.

[ECS и Workbench](../../../../IgdrasilRuntime/Docs/scene-lighting/) ·
[Параметры материалов](../material-properties/) · [Rune](../../rune/).

Код и документация подготовлены с помощью ИИ.
