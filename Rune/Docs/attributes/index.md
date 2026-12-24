---
title: Атрибуты Properties и validation metadata
order: 7
category: Guides
tags: [rune, properties, attributes, validation, materials]
related-api:
  - IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPropertyDefinition
  - IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPropertyMetadata
  - IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPropertyAttributeRegistry
  - IgdrasilEngine.Engine.Bifrost.Forge.ForgeParameters
---

## Объявление

Атрибуты Rune 0.6.0 стоят перед property, на отдельных строках или на одной
строке с объявлением. Несколько атрибутов допустимы. Старый синтаксис без них
сохранён. Каждый атрибут и его аргументы сохраняют исходные Line/Column/Length
в UTF-16, с нулевой нумерацией. Для metadata, созданной из C#, Line равен -1.

Внутри существующего Properties:

~~~text
[Range(0, 1)]
[Clamp]
[DisplayName("Metallic Factor")]
[Tooltip("Controls surface metallic response.")]
[Group("Surface")]
Float MetallicFactor = 1

[Range(0.001, 1000)] [Logarithmic] [Step(0.01)] [Unit("m")]
Float Distance = 1

[Enum(0, 1, 2)]
Int Mode = 0

[Min(1)] [Max(1024)] [PowerOfTwo]
UInt SampleCount = 8

[Color] [HDR]
Vector4 Emission = (1, 1, 1, 1)

[SRGB] [NoMipmaps]
Texture2D Albedo = "Textures/Albedo.png"

[Linear] [NormalMap]
Texture2D Normal = "normal"
~~~

Общая grammar: `[Identifier]` или `[Identifier(literal, ...)]`. Литералы —
десятичные числа (включая знак и exponent), JSON-escaped строки и true/false.
Аргументы initial attributes описаны ниже; наличие boolean в общей grammar
не делает его допустимым аргументом Range. Expressions, вызовы пользовательских
функций и исполняемые атрибуты отсутствуют. Один attribute argument list должен
умещаться в строку; сам property может следовать на следующей строке.

## Контракты

Все имена case-sensitive, все повторяющиеся initial attributes запрещены.

| Категория | Атрибут | Контракт |
| --- | --- | --- |
| Value | Range(min,max), Min(value), Max(value) | Inclusive bounds; совместные bounds пересекаются |
| Value | NonZero | Нулевые компоненты запрещены |
| Value | Finite | NaN/Infinity запрещены; Forge float parameters и без атрибута всегда finite |
| Value | Enum(...) | Числовые scalar значения; для Int/UInt также textual labels и явные label/value pairs |
| Value | PowerOfTwo | Положительная степень двойки; только Int/UInt |
| Policy | Clamp | Только явное исправление по Range/Min/Max; требует хотя бы одного bound |
| Presentation | DisplayName(text), Group(text), Unit(text) | Подпись, группа и отображаемые единицы; без преобразования значений |
| Documentation | Tooltip(text) | Документация property |
| Presentation | Color, HDR | Color editor hints для Vector3/Vector4; без shader conversion |
| Presentation | Step(number) | Положительный шаг редактора; setter не округляет значение |
| Presentation | Logarithmic | Положительные конечные bounds, min < max, представимые данным типом |
| Presentation | Hidden, ReadOnly | Только поведение будущего editor UI; runtime setters остаются доступны |
| Resource | SRGB | Texture2D должен быть sRGB view |
| Resource | Linear | Texture2D/UIntTexture2D должен быть linear view |
| Resource | NormalMap | Float texture с linear view; layout/encoding нормалей задаёт разработчик |
| Resource | NoMipmaps | Требуется ровно один mip level |

Range/Min/Max/NonZero/Finite/Clamp поддерживают Float/Double/Int/UInt и
Vector2/3/4. Векторы проверяются **покомпонентно**. Enum — только scalars;
PowerOfTwo — только integers. Double metadata поддерживается, но существующий
Forge backend не поддерживает Double uniform slots. Numeric constraints для
матриц не объявлены. Все Forge matrices по-прежнему проверяются на finite перед
upload. Editor-only metadata не добавляет shader instructions, slots или bindings.

Пустое пересечение bounds, fractional integer bounds/Enum, дубли Enum, конфликт
SRGB с Linear/NormalMap, неподходящий тип property и неизвестное имя — ошибки.
Bounds и Enum float нормализуются к представимому float, чтобы Range(0.1,...) не
отклонял float 0.1 из-за его двоичного представления. Source literals сохраняются.

## Runtime validation

~~~csharp
var shader = RuneShaderDefinition.Parse(source);
using var parameters = new ForgeParameters(shader.Properties);
parameters.SetFloat("MetallicFactor", 2f); // Clamp -> 1
parameters.SetUInt("SampleCount", 16);    // accepted
// SetUInt("SampleCount", 3) throws: PowerOfTwo
// SetInt("Mode", 4) throws: Enum

var metadata = shader.Properties.Single(p => p.Name == "MetallicFactor").Metadata;
Console.WriteLine(metadata.Tooltip);
Console.WriteLine(metadata.Minimum);
Console.WriteLine(metadata.Maximum);
~~~

Дефолты проходят ту же проверку, включая явный Clamp. Без Clamp неверные
assignments отклоняются. Clamp не исправляет Enum, PowerOfTwo, NonZero,
NaN/Infinity, texture type/color-space или другие несвязанные нарушения.
Например, [Range(1,8)] [Clamp] [PowerOfTwo] принимает 100 как 8, но отклоняет 3.
Все vector components проверяются до записи первого byte. Ошибка не меняет
uniform bytes, version, dirty state или retained texture binding.

ForgeParameterLayout повторно проверяет схему и defaults, в том числе после
binary deserialization. Forge material/pipeline/compute instances используют
тот же layout и ForgeParameters. Отдельной альтернативной системы editor
metadata нет. Metadata сохраняется в editable Rune, compiled shader definitions
и binary asset bundles; это проверено реальными serializer/compiler tests.
Сериализованный schema/default повторно валидируется при создании instance.
Сам ForgeParameters не вводит нового material-value serialization format.

SetTexture проверяет фактические ColorFormat и MipLevels перед retain/заменой
binding. LoadTextures проходит через тот же setter. Loader выбирает подходящий
ресурс; metadata не перекодирует пиксели и не меняет sRGB view молча.
SetTexture(null) использует existing linear white fallback и потому не подходит
для SRGB property. Незагруженный SRGB default тоже отклоняется перед draw/dispatch.
NormalMap не доказывает содержимое текстуры: проверяются linear resource
requirements, а encoding остаётся соглашением материала.

Forge сейчас создаёт только single-mip texture/image views, включая render targets
и external images; ForgeTexture.MipLevels документирует этот backend contract.
NoMipmaps validation сохраняется как явный контракт для будущих multi-mip ресурсов.

## Текстовые Enum в 0.7.0

~~~text
// Автоматическая нумерация: Opaque=0, Masked=1, Transparent=2
[Enum("Opaque", "Masked", "Transparent")]
Int Mode = 0

// Явные ID; порядок элементов можно менять без изменения ID
[Enum("Opaque" = 0, "Masked" = 1, "Transparent" = 4)]
UInt BlendMode = 0
~~~

~~~csharp
material.SetEnum("Mode", "Transparent");
computeProgram.SetEnum("BlendMode", "Transparent");
pipeline.Parameters.SetEnum("Mode", "Opaque");
pipeline.GetParameters("Compute").SetEnum("Mode", "Masked");
// Тот же метод доступен на самостоятельном ForgeParameters.
~~~

Названия в примерах — properties соответствующего shader/pipeline. SetEnum
доступен на ForgeParameters и ForgeParameterizedObject (materials/compute).
Метки case-sensitive; GPU получает обычный Int/UInt. Строковые defaults не
вводятся: default остаётся числом. Enum не создаёт Slang enum type или constants.

Поддерживаются ровно три формы: только числа, только строки, либо чередующиеся
записи "Label" = число. Смешанная автонумерация с отдельными explicit IDs не допускается.
Текстовые формы разрешены только на Int/UInt. Numeric Enum на Float/Double/Int/UInt
сохраняет прежнее поведение; SetFloat/SetInt/SetUInt по-прежнему проверяют membership.

Все метки должны быть непустыми и уникальными; все значения — уникальными,
целыми и представимыми выбранным Int/UInt. Aliases одного ID не вводятся.
Допускаются отрицательные Int ID и полный диапазон UInt до 4294967295.
Каждый option должен удовлетворять Range/Min/Max/NonZero/PowerOfTwo; Clamp не
исправляет список Enum. Неверный default тоже отклоняется. Неизвестная метка,
неверный тип или отсутствие textual Enum дают ошибку до изменения bytes/version.

Metadata.EnumOptions — неизменяемые ShaderEnumOption(Label,Value) в порядке
объявления. Value хранится как lossless double для 32-bit Int/UInt, согласованно
с прежним EnumValues. Metadata.ResolveEnum(label) разрешает метку без изменения
материала. EnumValues остаётся числовым API. Исходные literal arguments сохраняются
в editable source и raw/compiled asset bundles; options восстанавливаются общим
validator. Новые поля GPU layout или validation instructions в shaders не нужны.

Перестановка автоматически нумеруемых меток меняет их ID; для сохраняемых материалов
используй explicit IDs. Label переименование меняет строковый C# lookup, но не
explicit GPU ID. C# строковые вызовы редактором автоматически не переписываются.

VS Code/Rider получают общий registry contract: argument templates, три Enum
signatures, hover с объявленными метками и numeric default-value completion с
label в detail, когда property успешно разрешён parser. Incomplete/invalid Rune
declarations по-прежнему получают syntax diagnostics; numeric choices требуют
доступной metadata. Числовые значения вставляются в source без преобразования
default в строку. [Фактические проверки](../validation/).
### Явные значения через = (0.7.1)

~~~text
[Enum("Low" = 16, "Medium" = 64, "High" = 128, "Ultra" = 256)]
Int Steps = 64
~~~

~~~csharp
material.SetEnum("Steps", "High"); // 128
~~~

Знак равенства связывает string label с numeric ID. Внутренние metadata и GPU
layout сохраняются: Arguments по-прежнему содержит пары literals, EnumOptions
и SetEnum используют прежние Int/UInt значения. Имя слева обязано быть строкой,
справа требуется число; type/range/duplicate validation остаётся общей.
Оператор разрешён в Enum, не в остальных property attributes.

Старый source `[Enum("Low",16,"High",128)]` и binary assets 0.7.0 читаются для
совместимости. ToEditable/ToString всегда выводят `[Enum("Low" = 16, "High" = 128)]`.
Автонумерация `[Enum("Low","High")]` и numeric `[Enum(16,128)]` не меняются.
Позиции literal arguments относятся к оригинальному source и учитывают `=`/spaces.

Signature help показывает `Enum("Label" = value, ...)`; после `=` предлагаются
numeric literals, после string label доступна подсказка `=`. Existing TextMate
assignment scope уже подсвечивает этот оператор. [Матрица проверок](../validation/).
## Общий metadata API и IDE

ShaderPropertyDefinition.Attributes и Metadata неизменяемы через public API.
Metadata предоставляет Name, Type, DefaultValue, Attributes, Minimum, Maximum,
EnumValues, EnumOptions, Clamp, DisplayName, Tooltip, Group, Unit, Step, Color, HDR, Hidden,
ReadOnly, Logarithmic и Has(name). Resource declarations доступны через Attributes
и проверяются ValidateTexture(format,mipLevels). Ошибки содержат имя property,
отклонённое значение и нарушенное условие; ShaderPropertyValidationException
сохраняет ответственный attribute/argument для source diagnostics.

ShaderPropertyAttributeRegistry — общий список descriptor contracts с category,
signature, argument kind/count, type compatibility и documentation. Общий parser
разбирает generic declaration; новые presentation attributes не требуют изменения
lexer. Новые runtime constraints дополнительно требуют реализации их правила в
общем metadata validator. Произвольный executable extension code не допускается.

VS Code и Rider используют общий Rune server: подсветка `[Name]`, completion имён
с учётом следующего property type, argument hints, signature help, hover документация
атрибута/property и validation с исходными source ranges. Временно незакрытый `[` не
отключает completion. Числа/пустая строка в argument hints — literal templates,
не предположение о допустимом диапазоне конкретного материала.

[Forge material properties](../../../BifrostWrapper/Docs/forge/material-properties/) ·
[Embedded Slang](../slang/) · [Проверки](../validation/).

Код и документация подготовлены при помощи AI.
