---
title: Именованные render attachments и ресурсы постэффектов
order: 12
category: Guides
tags: [forge, rune, mrt, attachments, post-processing, optional]
related-api:
  - IgdrasilEngine.Engine.Bifrost.Forge.ForgeRenderTargetOptions
  - IgdrasilEngine.Engine.Bifrost.Forge.ForgeColorAttachmentOptions
  - IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderAttachmentInput
  - IgdrasilEngine.Engine.Rendering.Components.SceneCamera
  - IgdrasilEngine.Engine.Rendering.SceneEffectTextureInput
---

## Что было переиспользовано

| Возможность до изменения | Аудит | Результат |
| --- | --- | --- |
| MRT в одном geometry draw | Implemented | Сохранён existing Vulkan dynamic rendering |
| Независимые форматы | Implemented | ColorFormats, до восьми slots и аппаратного лимита |
| Sampling отдельного attachment | Implemented | GetColorTexture(index), InputColor index, typed properties |
| Имена attachments | Missing | ColorNames и target-local lookup |
| External attachments | Incomplete | Existing External On; добавлены named read-only subsets |
| Произвольные shader textures | Implemented | Existing Texture2D/UIntTexture2D, восемь properties |
| Общие geometry resources камеры | Incomplete | SceneAttachments без дублирования по материалам |
| Optional inputs | Missing | InputTexture + Bool availability + typed zero fallback |
| Независимые per-color операции | Incomplete | ColorAttachment / ForgeColorAttachmentOptions |
| Независимые sampler views | Missing | WithSampler и InputTexture Sampler |
| Отсутствующие outputs при смешанной геометрии | Requiring validation | Typed zero completion compiled SPIR-V, проверено перекрытием |

Нового lighting backend или обязательного G-buffer нет. Lit, SSR и SSCS не
изменяются. Existing Bindings по-прежнему задают aliases Properties/Engine;
новый InputTexture привязывает уже объявленную texture property для конкретного
Pass, используя существующие descriptor slots, параметры и scheduling.

## Имена и форматы

~~~text
RenderTarget "Geometry"
{
    ColorFormats Rgba16Float Rgba16Float Rgba8 Rgba8
    ColorNames Color Normal Material Albedo
    DepthFormat Depth32Float
    Samples 4
}
~~~

ColorNames — необязательный полный список в порядке SV_Target0, SV_Target1, ... .
Имена — уникальные case-sensitive identifiers `[A-Za-z_][A-Za-z_0-9]*`, scoped
к одному target. Они могут быть любыми, не являются enum PBR semantics.
Без списка остаются прежние индексы. Duplicate names и неполные списки запрещены.

Стандартные Slang outputs:

~~~slang
struct Output
{
    float4 color    : SV_Target0;
    float4 normal   : SV_Target1;
    float4 material : SV_Target2;
    float4 albedo   : SV_Target3;
};
~~~

Формат каждого slot задаёт разработчик. Например: HDR Color RGBA16Float,
world Normal RGBA16Float (XYZ), Material RGBA8 (metallic, roughness, occlusion,
validity/reserved), linear Albedo RGBA8 и Depth32Float. Это только пример.
Emission, MotionVectors, UserHeat, integer IDs и другие names разрешены.
Выход uint/uintN требует unsigned attachment; float/floatN — floating-point или
normalized attachment. Несовпадение numeric type отклоняется до pipeline creation.
RGBA8 здесь linear; Rgba8Srgb выбирается явно.

~~~csharp
using var target = graphics.CreateRenderTarget(new(1280,720)
{
    ColorFormats = [ForgeRenderTargetColorFormat.Rgba16Float,
        ForgeRenderTargetColorFormat.Rgba16Float, ForgeRenderTargetColorFormat.Rgba8],
    ColorNames = ["Color", "Normal", "Material"],
    DepthFormat = ForgeRenderTargetDepthFormat.Depth32Float,
    Samples = 4
});
using var normals = target.GetColorTexture("Normal");
using var nearest = normals.WithSampler(new() { Filter = ForgeSamplerFilter.Nearest });
material.Parameters.SetTexture("Normals",nearest);
~~~

GetColorTexture(name) возвращает independently retained single-sample view,
включая resolve. Caller освобождает его и повторно получает view после resize.
WithSampler не копирует pixels и удерживает исходное изображение. Integer views
требуют Nearest; U/V addressing независимы. Межпроцессные external interop textures
сохраняют свой publication sampler и не допускают WithSampler.

## Точный Rune binding contract

~~~text
Properties
{
    Texture2D Normals = "black"
    Bool HasNormals = false
    UIntTexture2D UserIds = "black"
    Bool HasUserIds = false
}
RenderTarget "Scene"
{
    External On
    ColorFormats Rgba8
    ColorNames Color
    DepthFormat Depth32FloatStencil8
}
~~~

Внутри графического или compute Pass:

~~~text
InputTexture Normals "Scene" Normal Optional HasNormals Sampler Nearest ClampToEdge ClampToEdge
InputTexture UserIds "Scene" UserIds Optional HasUserIds
~~~

Форма: `InputTexture Property "Target" Attachment [Optional BoolProperty]
[Sampler Filter AddressU AddressV]`. Attachment — имя либо decimal index.
Filter: Nearest/Linear. Address: Repeat/MirroredRepeat/ClampToEdge/ClampToBorder.
Одна texture property и availability flag могут задавать только один route в Pass.
Sampler clauses необязательны; без них используется sampler исходного attachment.
Required input записывается без Optional и должен присутствовать в declaration.

External read-only declaration задаёт обязательный subset форматов/имён;
фактический target может содержать дополнительные colors. Named slots отображаются
по имени, без требования одинакового индекса. Неназванные slots отображаются по
индексу. Размеры, Samples, требуемые depth/storage и numeric formats проверяются.
Writer imports требуют полного совпадения output layout. Optional name,
отсутствующее в обязательном subset внешнего target, определяется по реальному
binding во время исполнения. Неизвестный local attachment — ошибка.

Сгенерированные declarations используют существующий material layout:

~~~slang
// Например, при первом/втором texture property:
[[vk::binding(4, 0)]] Sampler2D Normals;
[[vk::binding(5, 0)]] [vk::image_format("unknown")] Sampler2D<uint4> UserIds;
// HasNormals / HasUserIds — обычные Bool Properties в binding 3;
// runtime обновляет их перед записью соответствующего Pass.
~~~

Binding numbers определяются порядком texture Properties, numeric slots — общим
ForgeParameterLayout. Properties aliases через Bindings поддерживаются как раньше.
Не создаётся отдельный sampling helper для каждого attachment:

~~~slang
float4 n = Normals.SampleLevel(uv, 0);
uint4 id = UserIds.Load(int3(pixel, 0));
uint2 size = RuneTextureSize(Normals);
// Либо Normals.GetDimensions(width, height).
~~~

В compute применяется тот же InputTexture, Properties и sampler contract.
Изображения storage-output по-прежнему объявляются через Storage On / RuneOutput;
InputTexture описывает sampled read, не storage alias.

## Optional и per-pixel validity

Если optional attachment отсутствует, texture property всегда получает валидную
1×1 **нулевую** texture соответствующего numeric type, а Bool flag — false.
Float fallback: RGBA8 (0,0,0,0); unsigned fallback: RGBA32Uint (0,0,0,0), nearest.
Размер fallback — 1×1. Required missing resource выдаёт diagnostic с target,
attachment и/или property; unrelated scene color не подставляется.

Availability означает наличие ресурса, **не валидность каждого pixel**.
При смешанной геометрии разработчик задаёт собственный pixel contract: например,
Normal.a=1 для записанного normal и 0 для neutral/missing; Material.a может
использоваться аналогично. Для SSR разработчик может выбрать reconstruction
из depth, когда нет attachment или pixel invalid. Численный SSR fallback здесь
не реализован.

Для каждого действующего target layout compiled fragment SPIR-V дополняется
только отсутствующими output locations, с типизированным нулевым store перед
возвратом entry point. Authored outputs не переписываются. Depth/stencil,
discard, coverage и MSAA выполняются в том же draw. Поэтому ближний legacy
single-output материал не оставляет normals/material/IDs скрытого объекта.
Явно объявленные, но неинициализированные outputs остаются ответственностью
shader author. Floating-point MSAA resolves усредняются, integer resolves
используют SampleZero и сохраняют точные значения; для per-pixel validity на
краях учитывайте coverage. Data attachments заменяются surviving fragments,
а не смешиваются с radiance; alpha blend применяется к color slot 0. Такой MRT
blending требует поддерживаемый independentBlend. Политику прозрачных слоёв
задаёт разработчик.

## Clear / load / store

Старый unnamed MRT без overrides сохраняет прежний общий camera clear для всех
float attachments. Новый named MRT без overrides сохраняет camera clear в slot 0
и очищает secondary slots нулями. SetView вызывается **до BeginPass**.
Явные per-color options отменяют этот default и должны задавать все slots:

~~~text
ColorAttachment 0 Clear Store 0.02 0.03 0.04 1
ColorAttachment 1 Clear Store 0 0 0 0
ColorAttachment 2 Load Store 0 0 0 0
~~~

Форма: `ColorAttachment Index Load Store [UInt] R G B A`.
Entries идут по порядку от нуля. Для точных integer clears:
`ColorAttachment 0 Clear Store UInt 4294967295 0 0 0`.
Load/Store values соответствуют existing ColorLoad/ColorStore enums.
ColorLoad/ColorStore остаются общим default, когда overrides отсутствуют.
Depth/stencil operations независимы. CPU plan и native recording запрещают
Load/read до Store, feedback через target aliases и invalid numeric bindings.

~~~csharp
frame.SetView(view);
frame.BeginPass(target,new()
{
    ColorAttachments = [
        new() { ClearColor = view.ClearColor },
        new() { ClearColor = new(0,0,0,0) },
        new() { Load = ForgeAttachmentLoadOperation.Load }
    ]
});
// Geometry draws...
frame.EndPass();
~~~

## Camera и composition

~~~csharp
camera.SceneColorFormat = ForgeRenderTargetColorFormat.Rgba16Float;
camera.SceneDepthFormat = ForgeRenderTargetDepthFormat.Depth32Float;
camera.SceneAttachments.AddRange([
    new() { Name="Normal", Format=ForgeRenderTargetColorFormat.Rgba16Float },
    new() { Name="Material", Format=ForgeRenderTargetColorFormat.Rgba8 },
    new() { Name="Albedo", Format=ForgeRenderTargetColorFormat.Rgba8 }
]);
~~~

Color — location 0; дополнительные locations идут в порядке SceneAttachments.
Без этого списка никакие дополнительные изображения не создаются. Scene target
создаётся при активных эффектах либо explicit SceneAttachments. Geometry materials
и Window-target geometry pipelines рисуют в общий context; их обычные pass scope,
load/store и порядок сохраняются. Для автоматически выбранного layout оставьте
ColorAttachments/Samples render-state requirements равными default 0.

Scene сохраняет исходные geometry color/depth/custom attachments на протяжении
всей цепочки. Previous — накопленный цвет, Output — destination текущего эффекта.
Ping-pong targets содержат только цвет; post effects не перезаписывают geometry
attachments. Local intermediates принадлежат конкретному pipeline и доступны через
InputTexture после Store; explicit external textures задаются обычным SetTexture.
Camera path имеет Samples 1; произвольные MRT/MSAA layouts доступны standalone
через existing ForgeRenderSchedule/ExecuteWithTargets, с sampled resolves.

Дополнительная C# привязка без Rune InputTexture:

~~~csharp
var effect = new ScenePostEffect(pipeline);
effect.TextureInputs.Add("Normals",new("Scene","Normal","HasNormals"));
camera.PostProcessing.Add(effect);
~~~

ColorIndex constructor сохранён; ColorName выбирает имя вместо индекса.
AvailabilityProperty делает route optional и требует существующую Bool property.
C# route применяется ко всем passes; explicit Rune InputTexture данного Pass
имеет приоритет. Scene/Previous доступны C# property routes без дополнительного
RenderTarget import; custom targets требуют External On и effect.Targets.
Geometry data не освобождаются до замены camera context/resize или Dispose.
При resize pipeline меняет views и descriptors; queued native snapshots удерживают
old images/samplers до окончания frames-in-flight. Routine device-wide wait не
добавлен. Readback в тестах намеренно синхронный.

## Отдельная сцена RenderWorkbench

Новые файлы в соседнем RenderWorkbench:

- AttachmentTestScene.cs;
- Shaders/attachments-diagnostic.rune;
- Shaders/attachments-effect.rune.

Production Lit/SSR/SSCS и default loader не меняются. Shader files загружаются из
явно переданного каталога; при упаковке приложения включите их как обычные assets.

~~~csharp
MeshPrimitives.RegisterAll();
var demo = new AttachmentTestScene(Igdrasil.Graphics,Igdrasil.Assets,compiler,
    shaderDirectory); // каталог с двумя новыми .rune files
SceneManager.Add("Attachments",demo.Scene);
SceneManager.Load("Attachments");
// Между кадрами:
demo.SetGeometryAttributes(false); // minimal forward + optional flags false
demo.SetGeometryAttributes(true);  // HDR color, normals, material, albedo, UserHeat
// После unload сцены и до уничтожения context:
demo.Dispose();
~~~

Диагностический normal shader рассчитан на используемый в примере uniform scale;
production normal transform/channel layout задаются разработчиком. Сцена содержит
два независимых effect instances с Weight .1/.2, без изменения lighting equations.

[Композиция](../post-processing/) · [Render targets](../render-targets/) ·
[Результаты проверок и матрица критериев](./validation/).

Код и документация подготовлены при помощи AI.
