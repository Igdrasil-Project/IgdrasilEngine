---
title: Scroll v1 — декларативные экземпляры Rune
order: 12
category: Guides
tags: [scroll, rune, presets, assets, inheritance, yaml]
related-api:
  - IgdrasilEngine.Engine.Bifrost.Scroll.ScrollSerializer
  - IgdrasilEngine.Engine.Bifrost.Scroll.ScrollResolver
  - IgdrasilEngine.Engine.Bifrost.Scroll.ScrollRuntime
  - IgdrasilEngine.Engine.Rendering.ScrollAssets
---

## Контракт Scroll v1

Rune определяет программу и Properties. Scroll задаёт значения её экземпляра.
Forge создаёт исполняемые ресурсы, Bifrost исполняет GPU-команды, Igdrasil загружает
ассеты и связывает их со сценой. Scroll не содержит кода и не запускает GPU при чтении.

Официальное расширение — **.scroll**, language ID — **scroll**. Расширения .mat,
.material, .rmat, .runemat и .imat автоматически не регистрируются. При необходимости
настройте file associations редактора самостоятельно.

```yaml
version: 1
name: Copper
type: Pipeline
shader: Shaders/Lit/Standard
parameters:
  Tint: (0.95, 0.64, 0.54, 1)
  Albedo: Textures/Copper/Albedo
  RoughnessFactor: 0.15
  RoughnessIndex: W
  Enabled: true
```

| Поле | Правило |
|---|---|
| version | Обязательное целое; поддерживается только 1. Иные значения дают SCROLL1005, без попытки миграции. |
| name | Обязательное непустое отображаемое имя; не заменяет asset key. |
| type | Категория экземпляра. В v1 поддерживается Pipeline. Обязательно у корня. |
| shader | Canonical project asset key Rune definition. Обязательно у корня. |
| parent | Необязательный ключ одного родителя Scroll. |
| parameters | Mapping локальных overrides; отсутствующее поле и {} допустимы. |

Неизвестные root fields, повторные YAML keys и параметры, null, YAML tags, anchors,
вложенные объекты и неверные типы дают ошибки. Поддерживается один YAML document
размером до 1 MiB. Используется YamlDotNet 17.1.0 (MIT), node model; произвольная
десериализация .NET типов не применяется. `type` не является именем .NET класса.
Имена параметров, labels и canonical asset keys регистрозависимы; reserved texture defaults следуют существующему case-insensitive Forge contract.

### Значения по Rune Properties

Конечный тип задаёт Rune, а не эвристика YAML. Числа читаются invariant culture.

| Rune type | Scroll value |
|---|---|
| Bool | true / false |
| Int / UInt | Десятичное целое в границах типа; либо объявленный Enum label |
| Float / Double | Числовой scalar, проверяемый Rune validation |
| Vector2 / Vector3 / Vector4 | `(1, 2, ...)` либо `[1, 2, ...]`, точное число компонентов |
| Matrix2x2 / Matrix3x3 / Matrix4x4 | Identity либо плоский tuple/sequence из 4 / 9 / 16 чисел, порядок Rune |
| String | Текстовый scalar, включая quoted строки |
| Texture2D / UIntTexture2D | Asset reference, проверяемая по типу и texture metadata |

Decoder поддерживает все перечисленные serializable Rune types. Исполняемый Forge
layout сейчас поддерживает Float, Int, UInt, Bool, vectors, matrices и textures;
String/Double отклоняются фабрикой до GPU allocation и builder-валидацией SCROLL2011.
Новый GPU parameter layout ради Scroll не вводится.

Range, Min, Max, Enum, NonZero, Finite, PowerOfTwo и Clamp используют существующую
ShaderPropertyMetadata. Clamp применяется только там, где он явно разрешён Rune.
Неправильные размерности, дробные Int, переполнение UInt и неизвестные имена не исправляются.

```text
[Enum("X", "Y", "Z", "W")] Int RoughnessIndex = 0
[Enum("Low" = 16, "High" = 128)] Int Quality = 16
```

```yaml
parameters:
  RoughnessIndex: W  # то же значение, что 3
  Quality: High      # то же значение, что 128, не ordinal 1
```

Labels сравниваются точно. Для числового label используйте quotes: при
`[Enum("16" = 128, "Low" = 16)]` значение `16` — ID 16, а `"16"` — label с ID 128.
Quoted labels сохраняются при сериализации. Отдельных Enum declarations в Scroll нет.

### Текстуры и зависимости

`white`, `black`, `normal` и пустая строка обозначают существующие linear defaults
ForgeContext (пустая строка — white). Прочие строки — canonical image asset keys
из того же IAssetManager, что используется игрой. Пакетные ImageAsset декодируются
существующим ImageAsset.Decode и загружаются в существующий ForgeAssetCache.

SRGB, Linear, NormalMap и NoMipmaps проверяются общей metadata. Упакованный ImageAsset
загружается как sRGB только для свойства с SRGB; для одного изображения могут
кэшироваться отдельные linear/sRGB views. Linear defaults несовместимы с SRGB.
Текущий Forge image loader создаёт один mip level; генерация mip chain не добавлена.

UIntTexture2D требует существующую integer ForgeTexture, зарегистрированную в
IAssetManager. PNG/JPEG и normalized defaults не становятся integer textures.
Автоматический packaging integer images сейчас отсутствует; builder и IDE сообщают
об этом явно. Это ограничение image pipeline, а не новый Scroll texture subsystem.

Asset identity следует существующей упаковке: путь относительно assetDirectory,
разделитель `/`, без расширения для Scroll/Rune/images. Например:
`Assets/Materials/Copper.scroll` → `Materials/Copper`. `name: Красная медь` этого не меняет.
Одинаковые canonical keys разных файлов диагностируются как неоднозначность.

Наведите курсор на заголовок `Shader` в VS Code или Rider. Rune 0.8.1 покажет
готовую строку для Scroll. Для файла `Assets/Shaders/Lit/Standard.rune` это
`shader: "Shaders/Lit/Standard"` при корне ассетов `Assets`.
Начиная с 0.8.2 путь вычисляется от корня вложенного проекта даже при открытии всего репозитория.
В Scroll наведите курсор на `name` или его значение. Для файла `Assets/Materials/Copper.scroll` подсказка покажет `parent: "Materials/Copper"`.

ResolvedScroll.Dependencies содержит shader, родителей и транзитивные texture references;
defaults туда не входят. Ссылки не разрешаются через второй реестр. Runtime resolver
получает lookup существующего AssetManager, build resolver — результаты существующих importers.

### Наследование

```yaml
version: 1
name: RoughCopper
parent: Materials/Copper
parameters:
  RoughnessFactor: 0.85
```

Порядок: Rune defaults → root ancestor → промежуточные родители → локальные overrides.
Операция работает с typed values. Ребёнок наследует type/shader и должен сохранить
их точные эффективные значения. Name, identity, version и source ranges не наследуются.
Циклы, self-reference и цепочки глубже 128 документов отклоняются с inheritance chain.
Неизвестный формат родителя и ошибки его параметров не скрываются override ребёнка.

Синтаксиса reset-to-Rune-default в v1 нет: задайте literal Rune default явно.
null не является ни reset, ни допустимой texture reference.

ScrollParameter предоставляет Property/Metadata, RuneDefault, Value, SourceAsset,
Location, IsLocalOverride и IsInherited. Повторный GetScroll создаёт свежую операцию
resolution; внутри неё результаты immutable definitions не разрешаются повторно.
Не используйте один ScrollResolver как долговременный cache изменяемого asset source.

## Публичный API и владение

```csharp
using IgdrasilEngine.Engine.Bifrost.Scroll;
using IgdrasilEngine.Engine.Rendering;

var document = ScrollSerializer.Parse(File.ReadAllText(path), path);
var savedLocalOverrides = ScrollSerializer.Write(document);

// Когда ассеты уже загружены:
var scroll = Igdrasil.AssetManager.GetScroll("Materials/Copper");

// Для настроенного отложенного loader: запросит parent, Rune и texture dependencies.
scroll = await Igdrasil.AssetManager.LoadScrollAsync("Materials/Copper", cancellationToken);

using var first = cache.CreateScrollPipeline(Igdrasil.AssetManager, "Materials/Copper", context, compiler);
using var second = cache.CreateScrollPipeline(Igdrasil.AssetManager, "Materials/Copper", context, compiler);
first.Parameters.SetFloat("RoughnessFactor", 0.6f); // second и Scroll definition не меняются
first.Parameters.SetEnum("Quality", "High");
```

GetScroll/LoadScrollAsync — extensions из IgdrasilAuto; node parser/resolver и Forge
adapter находятся в BifrostWrapper. Loader сохраняет обычную ownership ассетов.
Следуйте правилам потока своего IAssetManager; GPU creation/Execute/Dispose выполняются
на owner rendering thread. LoadScrollAsync не переносит GPU работу на background thread.
Cancellation прекращает ожидание; уже поставленный в loader request не удаляется.

CreateScrollPipeline возвращает caller-owned ForgeRenderPipeline. Пайплайны имеют
независимые descriptors/parameters/targets. Texture uploads принадлежат cache,
параметры удерживают texture handles по существующим правилам Forge.
Обычная смена параметров не компилирует shader. Используются существующий shader
artifact cache и/или упакованный SPIR-V; нового механизма GPU pipeline interning нет.

Для geometry rendering используется существующий ключ компонента:

```csharp
cache.RegisterScrollPipeline(Igdrasil.AssetManager, "Materials/Copper", context, compiler);
meshRenderer.RenderPipelineAsset = "Materials/Copper"; // cache владеет этим pipeline
```

Прямые Mesh/Material/Pipeline и прежняя ручная конфигурация остаются рабочими.
В v1 Scroll type Pipeline не превращается автоматически в отдельный ForgeMaterial.

```csharp
using var effectPipeline = cache.CreateScrollPipeline(Igdrasil.AssetManager, "Effects/SSRHigh", context, compiler);
var effect = new ScenePostEffect(effectPipeline);
camera.PostProcessing.Add(effect); // позицию определяет сцена, не Scroll
// effect.Targets и effect.TextureInputs остаются существующими API маршрутизации.
```

Compute passes используют тот же CreateScrollPipeline и Execute. Schedule, dispatch,
External targets, optional attachments и композицию Scene/Previous/Output по-прежнему
определяют Rune/Forge/SceneRenderer. Preset не переставляет camera effects.

ScrollRuntime.Apply позволяет атомарно заменить параметры совместимого экземпляра.
Сначала проверяются/удерживаются все pending values, затем ForgeParameters.CopyFrom
заменяет состояние. Ошибка не меняет прежние bytes/bindings/version. Изменения defaults,
типов или shaders требуют нового совместимого pipeline через существующую фабрику.

## Builder и пакетные ассеты

AssetIndex автоматически распознаёт .scroll. ProjectAssetPackager/AssetBuildPipeline
перед записью bundles разрешает Scroll graph, проверяет Rune contracts, texture
references, Forge layout и pass plan. Ошибки содержат структурированные code/message/
original file/line/column ranges и попадают в обычную ошибку build node.
Проекты без Scroll продолжают использовать прежнюю цепочку importers.

```yaml
# igdrasil.build.yaml — существующие настройки builder
assetDirectory: Assets
packAssets: true
precompileShaders: true
```

ScrollAsset содержит versioned source YAML внутри существующего binary asset bundle;
внешний .scroll файл игроку не нужен. Сохраняются local overrides, исходные координаты,
asset registry keys и тот же порядок resolution. Нет второго binary asset format.
Родители/shaders/images упаковываются обычными importers и packing rules; все ассеты
asset root включаются по текущей политике, независимо от глубины references.
При precompileShaders shader modules обрабатывает существующий Slang precompiler.
Для raw Rune со внешними imports сохраняются ограничения прежнего source loader:
для standalone release используйте precompileShaders, а не filesystem paths машины автора.

Обычный static/universal loader регистрирует ScrollAsset по asset key, как остальные
объекты. GetScroll читает загруженные definitions; LoadScrollAsync запрашивает недостающие
зависимости через RequestAsset существующего loader, включая разные bundles.
Никакой регистрации shader/material по одному в application source не требуется.

Write сериализует **локальные** declarations, не разворачивая родителей. Порядок
параметров deterministic (ordinal), vectors/matrices канонически записываются как
Rune tuple scalars. Comments, whitespace и исходный quoting (кроме значимых quoted
scalar values) не являются lossless; editor save не вызывает Write автоматически.

Общего asset hot reload и asset-dependency incremental build в проверенной текущей
инфраструктуре нет. Scroll не добавляет watcher движка или device-wide idle.
Интеграционные точки: обновить asset source → новый GetScroll → Apply при совместимой
schema либо создание нового pipeline. Невалидный новый результат не заменяет действующий.
ResolvedScroll.Dependencies предназначен для будущей точечной invalidation.

## Language Server и IDE

Rune Language Server 0.8.0 обслуживает .rune и .scroll. Для Scroll не запускается
shader analysis/GPU. Используются тот же ScrollSerializer/Resolver и Rune metadata.
Workspace asset root учитывает assetDirectory из igdrasil.build.json/yaml/yml либо
обычный Assets. Open documents перекрывают disk snapshots. Versions/cancellation
сохраняются в общем document store, устаревшие публикации отбрасываются.

Поддерживаются root/category, shader, parent, property, bool, Enum и texture completion;
hover с constraints/default/effective provenance; definition shader/property/parent/texture;
document symbols; точные diagnostics, обновляющиеся при изменении open Rune/parent.
Диагностика unresolved references без доступного workspace отличается от подтверждённой
ошибки проекта. VS Code watcher обновляет discovery после создания/удаления файлов.
Открытые Scroll revalidate консервативно при изменении dependency snapshot.

Value completion ориентирован на block-style parameters из примеров. Сложные flow YAML
формы парсятся runtime, но полноценная flow-context completion не реализована.
Scroll formatting, references/rename assets, workspace-wide Rune rename и runtime
hot reload не заявляются. Встроенный Slang IntelliSense внутри Rune остаётся прежним.

VS Code: установить igdrasil-rune-0.8.0.vsix. Rider 262: установить rune-rider-0.8.0.zip
через Install Plugin from Disk. Оба пакета содержат тот же headless server и shared
Scroll TextMate grammar; .NET 8 нужен как прежде. Отдельный YAML extension не требуется,
его semantic providers на language ID scroll не дублируются. Подробности —
[установка](../installation/) и [матрица проверок](./validation/).

## Исполняемый пример

RenderWorkbench/ScrollDemo — отдельный диагностический проект, поскольку существующий
RenderWorkbench отсутствовал в текущем дереве при аудите. В нём Default/Copper/
RoughCopper/PackedMaterial, Enum channels, texture asset и SSRHigh/SSRLow presets.
DiagnosticEffect только масштабирует цвет; он **не реализует SSR**, имена presets
показывают конфигурацию потенциального solver contract.

```powershell
dotnet run --project RenderWorkbench/ScrollDemo/ScrollDemo.csproj -c Release
# Реальная precompiled упаковка, independent instances и GPU render:
$env:IGDRASIL_TEST_SLANGC = 'path/to/slangc'
dotnet run --project RenderWorkbench/ScrollDemo/ScrollDemo.csproj -c Release -- --run
```

Пример печатает canonical identities/dependencies из реального assets.bin.
GPU integration test проверяет compute → graphics, два независимых экземпляра и
ScenePostEffect с Previous, используя заведомо недоступный runtime compiler.

Изменения реализации, примера и документации подготовлены при помощи AI.

