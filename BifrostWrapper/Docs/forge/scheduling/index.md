---
title: Расписание проходов и общие render targets
order: 8
category: Guides
related-api: [ForgeRenderSchedule, ForgeRenderSchedulePlan, ForgeRenderSubmission, ShaderPassScope]
---

## Сначала submissions, затем Pass

ForgeRenderPipeline.Execute запускает самостоятельную цепочку. Для нескольких
pipelines используйте ForgeRenderSchedule: сначала соберите объекты, затем
исполните расписание отдельных Pass. ECS SceneRenderer использует этот же
исполнитель, а не вызывает полную цепочку для каждого объекта.

~~~csharp
var schedule = new ForgeRenderSchedule();
schedule.Submit(new("OpaqueA", firstPipeline,
    [pass => pass.Frame.Draw(firstMesh, pass.Material, firstTransform)])
    { WindowTarget = sharedScene });
schedule.Submit(new("OpaqueB", secondPipeline,
    [pass => pass.Frame.Draw(secondMesh, pass.Material, secondTransform)])
    { WindowTarget = sharedScene });
schedule.Execute(frame, width, height, view);
~~~

Задавайте SetObjectIdentity(entityGuid, meshIndex, mode) перед Draw каждого
объекта. ECS переносит world matrix, GUID, стабильный MeshIndex и ObjectIdMode
автоматически. Параметры, текстуры и transform сохраняются снимками на каждом
Draw. Material ID относится к экземпляру материала данного Pass.

## Scope, Order и зависимости

Draw выбирает Scene callback, Fullscreen triangle или Compute dispatch.
Scope определяет число вызовов:

| Scope | Выполнение |
| --- | --- |
| Automatic | GeometryBatch для Scene, Camera для Fullscreen/Compute |
| Object | По одному отдельному Pass на callback из Objects, включая fullscreen |
| GeometryBatch | Один geometry batch из релевантных objects |
| Camera | Один Pass на явный pipeline invocation для выбранной камеры |
| Scene | Один Pass на регистрацию scene post-processing эффекта |

Standalone Execute — один явный invocation: ему неизвестно число объектов внутри
пользовательского callback. Для Object scope используйте schedule с отдельными
Objects callbacks. Camera effects не допускают Object scope.

~~~text
Pass "Composite"
{
    Order -10
    After "Geometry"
    Scope Camera
    Draw Fullscreen
    // Target, inputs and stages...
}
~~~

After задаёт predecessor независимо от Order. Ссылка вида
After "OpaqueA/Geometry" относится к явно названному invocation. Неизвестные
зависимости и циклы отклоняются до записи. Локальные зависимости предшествуют
Order; при равном Order сохраняется порядок деклараций. Composed schedule
сохраняет локальную цепочку каждого pipeline.

Сначала исполняются geometry и все её prerequisites, затем остальные passes.
Готовые узлы сортируются по Order, затем ordinal invocation key. ECS использует
ключ экземпляра pipeline, назначенный при создании: обход entities/dictionaries
не выбирает порядок pipelines.

Имена Pass не определяют совместимость. GeometryBatch объединяется только при
одной и той же цели, общей камере, одинаковых Order и attachment options и
отсутствии зависимостей между объединяемыми узлами. Clear исполняется один раз
на batch. Последовательные зависимые Pass остаются разными: второму надо явно
объявить Load, если нужны предыдущие color/depth/stencil. Clear никогда
глобально не заменяется на Load.

## Владение и импорты

Обычный RenderTarget принадлежит своему pipeline. Одинаковые имена в разных
pipelines не связывают изображения. WindowTarget явно перенаправляет только
Window-выход конкретного invocation; это borrowed handle.

~~~text
RenderTarget "Scene"
{
    External On
    Size Viewport
    ColorFormats Rgba8
    DepthFormat Depth32FloatStencil8
}
~~~

Передайте Targets с парой "Scene" → sharedScene в submission или вызовите
ExecuteWithTargets. Все External On declarations должны быть связаны; другие
имена в map запрещены. Проверяются context, размеры, formats, samples и storage.
Pipeline освобождает свои sampled views, но не закрывает borrowed target.

Импорт не обещает валидных contents: native Forge отклоняет Load/sample
неинициализированного или discarded изображения. Между pipelines shared writers
предшествуют readers, даже если у consumer меньше Order. Общее имя без общего
handle не создаёт зависимость. Aliased read/write одного attachment запрещены.

Composed shared resources описывают один production epoch. Для нескольких версий
изображения используйте отдельные intermediates. Неоднозначные межpipeline
ping-pong зависимости образуют цикл и отклоняются. Локальные цепочки сохраняют
прежние правила.

При resize локальные targets заменяются транзакционно. Borrowed targets меняет
владелец и передаёт новые bindings. Если создание/валидация не удались, старые
ресурсы остаются. Queued frames удерживают native resource snapshots до
завершения slot fence, включая Dispose pipeline до Present.

PassExecuted сообщает о записанном логическом Pass, а не о завершении GPU и не
измеряет GPU duration.

См. [камерные эффекты IgdrasilRuntime](../../../../IgdrasilRuntime/Docs/render-execution/).
