---
title: Композиция независимых Rune постэффектов
order: 9
category: Guides
tags: [rune, forge, post-processing, composition, camera]
related-api:
  - IgdrasilEngine.Engine.Rendering.Components.SceneCamera
  - IgdrasilEngine.Engine.Rendering.ScenePostEffect
  - IgdrasilEngine.Engine.Rendering.SceneEffectTextureInput
  - IgdrasilEngine.Engine.Rendering.SceneRenderer
---

## Контракт ресурсов

SceneRenderer полностью рисует геометрию, затем эффекты в порядке
SceneCamera.PostProcessing, затем финальный цвет. Order и After упорядочивают
проходы внутри одного эффекта. Разные эффекты не перемешиваются даже при
одинаковых именах проходов и Order.

| Импорт Rune, External On | Значение в camera chain | Доступ |
| --- | --- | --- |
| Scene | Исходные color/depth завершённой геометрии | Чтение |
| Previous | Цвет предыдущего включённого эффекта; для первого — Scene | Чтение цвета |
| Output | Результат текущего эффекта | Запись |
| Другое имя | Явная привязка ScenePostEffect.Targets | Чтение |

Для композиции явно читай Previous; Scene всегда означает исходную геометрию.
InputDepth указывает Scene. Output нельзя читать, включая TextureInputs.
Локальные targets принадлежат pipeline: Reflections в двух pipeline — две
независимые картинки. Для нескольких экземпляров одного эффекта создай несколько
pipeline из одного определения, с отдельными Properties и локальными targets.

## Минимальный эффект и два независимых экземпляра

~~~text
Shader "ColorTransform"
{
    Properties
    {
        Float Factor = 1
        Float Offset = 0
    }
    RenderTarget "Previous"
    {
        External On
        ColorFormats Rgba8
        DepthFormat None
    }
    RenderTarget "Output"
    {
        External On
        ColorFormats Rgba8
        DepthFormat None
    }
    Pass "Apply"
    {
        Scope Scene
        Draw Fullscreen
        Target "Output"
        InputColor "Previous"
        DepthTest Off
        DepthWrite Off
        Fragment = """
        float4 main(float2 uv : TEXCOORD0) : SV_Target
        {
            float4 color = RuneSampleColor(uv);
            return float4(color.rgb * Factor + Offset, color.a);
        }
        """
    }
}
~~~

~~~csharp
var first = graphics.CreateRenderPipeline(definition, compiler);
var second = graphics.CreateRenderPipeline(definition, compiler);
first.Parameters.SetFloat("Factor", .5f);
second.Parameters.SetFloat("Offset", .2f);
camera.PostProcessing.Add(first);
camera.PostProcessing.Add(second); // Вход 0.4: (0.4 * 0.5) + 0.2 = 0.4.
camera.PostProcessing.Reverse();   // Теперь (0.4 + 0.2) * 0.5 = 0.3.
camera.PostProcessing[0].Enabled = false;
// Освободи first/second в Closing/OnClose: коллекция ими не владеет.
~~~

Add(pipeline), Insert(index, pipeline), AddRange, Remove(pipeline), RemoveAt,
Clear и Reverse доступны на ScenePostEffectCollection. Элемент коллекции теперь
ScenePostEffect: сам pipeline доступен через element.Pipeline. Все изменения
выполняй с потока приложения между записями кадра.

## Исходный цвет одновременно с накопленным

SSR может читать отражения из исходной сцены, смешивая их с накопленным цветом.
Объяви Scene с ColorFormats Rgba8 / DepthFormat Depth32FloatStencil8, а в
Properties — Texture2D OriginalSceneColor = "white". Основной проход использует
InputColor "Previous" и InputDepth "Scene". Дополнительная привязка явная:

~~~csharp
var effect = new ScenePostEffect(ssrPipeline);
effect.TextureInputs.Add("OriginalSceneColor", new("Scene"));
camera.PostProcessing.Add(effect);
~~~

RuneSampleColor читает накопленный цвет, OriginalSceneColor.SampleLevel(uv, 0) —
исходный. Для дополнительного внешнего импорта Mask объяви соответствующий
RenderTarget External On и добавь effect.Targets["Mask"] = target. Используй
InputColor/InputDepth/InputIds либо TextureInputs["MaskTexture"] = new("Mask", index).
Последняя привязка применяется ко всем внутренним проходам. Ключи Targets должны
точно совпадать с дополнительными импортами; Scene/Previous/Output переопределять нельзя.

## Несколько проходов и финальный вывод

Внутренние проходы могут писать локальные targets и читать их позднее, включая
compute intermediates. Последний проход — Fullscreen с Target "Output",
объявленным External On. Этот результат становится Previous следующего
включённого эффекта. Отключённый эффект не продвигает цепочку. Пустая цепочка
выводит геометрию напрямую.

Для совместимости терминальный Target Window разрешён и перенаправляется в
промежуточный output. Другие Window-проходы внутри эффекта запрещены. После
цепочки встроенный прекомпилированный fullscreen shader выводит накопленный цвет
в окно либо explicit output аргумента SceneRenderer.Draw. Slang для этого вывода
не требуется. Новый эффект не обязан содержать копирующий Present-проход:
SSR/SSCS Workbench сразу пишут Output.

## Форматы, resize, lifetime

SceneColorFormat выбирает линейный Rgba8, Rgba16Float или Rgba32Float. Импорты
объявляют соответствующий цветовой формат. В camera path Scene и два ping-pong
targets имеют Samples 1 и масштабируются RenderScale. DepthFormat None у
цветового импорта допускает фактический target с дополнительной глубиной:
импорт не получает права её читать. Требуемые depth/формат/samples/storage
проверяются; несовместимые импорты не преобразуются молча.

Локальные targets имеют собственные scale, формат, MRT/MSAA/storage по обычным
правилам Forge. Финальный Output — один совместимый цветовой attachment. Для geometry MRT у камеры доступны opt-in SceneAttachments и named/optional
InputTexture: [контракт attachments](../attachments/). MSAA layouts доступны
через standalone ForgeRenderSchedule с explicit bindings. Camera не создаёт
обязательный G-buffer.

Ping-pong картинки переиспользуются при неизменных размере/формате/контексте,
при resize заменяются. Native snapshots удерживают ресурсы до завершения frame
slot. Чтение и запись одной картинки одновременно отклоняются. Используются
существующие Vulkan attachment-to-shader переходы; нового device-wide ожидания
нет. Readback тестов отдельно ожидает GPU и не является исполнением игры.

## Диагностика и standalone

SceneRenderer.PassExecuted выдаёт фактический порядок invocation/pass.
CompositionDiagnostics описывает последний Draw: экземпляры, отключённые
регистрации, проходы, входы, выходы, владельцев и источник Presentation.
Пути SceneRenderer/... принадлежат renderer, Pipeline:<key>/... — pipeline,
Caller/... — вызывающему коду. Final GPU pass назван Composition/Present.

ForgeRenderPipeline.Execute/ExecuteWithTargets и ForgeRenderSchedule сохраняют
standalone-семантику: Window означает окно, External On требует явных bindings.
Автоматические Scene/Previous/Output существуют только в camera chain.
Для standalone запуска мигрированных SSR/SSCS передай все три импорта и
OriginalSceneColor для SSR; финальный вывод организует вызывающий код.

См. [расписание Forge](../scheduling/),
[игровое исполнение](../../../../IgdrasilRuntime/Docs/render-execution/) и
[результаты проверок](./validation/).

Реализация и документация подготовлены с помощью AI.
