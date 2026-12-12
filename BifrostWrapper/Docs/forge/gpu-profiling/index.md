---
title: GPU-профилирование Pass и кадра
order: 9
category: Guides
tags: [forge, rune, vulkan, profiling, timestamps]
related-api:
  - IgdrasilEngine.Engine.Bifrost.Forge.ForgeWindow
  - IgdrasilEngine.Engine.Bifrost.Forge.ForgeGpuFrameProfile
  - IgdrasilEngine.Engine.Bifrost.Forge.ForgeGpuPassTiming
---

Профилирование включается отдельно для каждого ForgeWindow. По умолчанию оно
выключено: timestamp queries не записываются и query pools не создаются.
Включение и выключение выполняются на rendering thread вне активного кадра.

~~~csharp
if (window.GpuTimestampSupport.IsSupported)
    window.GpuProfilingEnabled = true;

// Внутри обычного цикла приложения:
if (window.TryGetGpuProfile(out var profile))
{
    Console.WriteLine($"GPU frame {profile.FrameSerial}: {profile.DurationMilliseconds:F3} ms");
    foreach (var pass in profile.Passes)
        Console.WriteLine($"{pass.PassIndex}: {pass.Name} [{pass.Kind}, {pass.Width}x{pass.Height}]: {pass.DurationMilliseconds:F3} ms");
}
using var frame = window.BeginFrame();
if (frame is not null)
{
    pipeline.Execute(frame, width, height, drawScene);
    frame.Present();
}
~~~

Это фрагмент существующего rendering loop: window, pipeline, width, height и
drawScene предоставляются приложением. Для compute/fullscreen-only pipeline
drawScene можно опустить. Тот же сбор работает для ForgeRenderSchedule и
SceneRenderer: отдельный Rune-синтаксис или CPU stopwatch не нужны.

## Какие измерения возвращаются

ForgeGpuFrameProfile содержит номер приобретённого кадра, длительность GPU-кадра
в миллисекундах, неизменяемый список Passes и накопительный DroppedProfiles.
В каждом проходе доступны Name, PassIndex, Kind, Width, Height и
DurationMilliseconds. Размеры берутся с фактической цели данного прохода,
включая относительный Scale и resize; это размеры изображения, а не число
compute workgroups.

Standalone pipeline использует имена Rune Pass. Составной schedule возвращает
метки вида invocationKey/PassName. Прямые материалы сцены получают
Scene/Geometry. Повторные вызовы Object scope имеют отдельные записи с одним
именем и разными PassIndex. Автоматически добавленный оконный проход называется
Present; обычные неименованные ручные проходы — Graphics, Window или Compute.

Для ручных вызовов можно задать имя:

~~~csharp
frame.BeginPass(target);
frame.LabelGpuPass("Opaque geometry");
frame.Draw(mesh, material);
frame.EndPass();

frame.Dispatch(compute, storageTarget, groupsX, groupsY);
frame.LabelGpuPass("Lighting compute");
~~~

LabelGpuPass переименовывает текущий графический проход или последний dispatch.
Не вызывает GPU-работу самостоятельно; при выключенном профилировании не
записывает метку. Имя должно занимать 1..65535 UTF-8 байт.

## Отложенное чтение

Каждый frame slot владеет своим timestamp query pool. Reset и запись timestamps
выполняются командами GPU. Чтение сначала проверяет статус fence соответствующей
submission, затем availability всех результатов. Проверка fence нужна и для
различения поколений: доступные старые значения до исполнения нового reset
не являются результатом нового кадра.

TryGetGpuProfile возвращает false и null, если нового завершённого снимка нет.
Он не ждёт GPU: используются fence status и 64-битные query results с
availability, без WAIT/PARTIAL. Опрос разрешён и без BeginFrame, поэтому после
последней отправки результат можно получить даже при остановившемся rendering
loop. Обычная синхронизация frame slots внутри BeginFrame остаётся прежней.
В рабочем цикле достаточно одного опроса за кадр; не крутите busy-wait.

Хранится только последний готовый снимок. Если приложение читает реже rendering
loop, старые недоставленные снимки объединяются, а DroppedProfiles увеличивается.
Это bounded telemetry, а не архив всех кадров. Успешный опрос потребляет снимок;
FrameSerial последующих доставленных снимков всегда растёт. Отменённые и
непрофилированные кадры оставляют пропуски в нумерации. Уже отправленные captures
можно дочитать после выключения; query pools живут до безопасного переиспользования
слота или закрытия окна.

## Как интерпретировать время

Начала интервалов пишутся на TOP_OF_PIPE, окончания — на BOTTOM_OF_PIPE.
GPU-кадр охватывает записанные rendering commands до финального перехода
swapchain image в PresentSource. Он исключает CPU recording, acquisition и
ожидание показа изображения; это не end-to-end frame latency и не CPU FPS.

Каждый Pass получает отдельную пару timestamps, в том числе compute и fullscreen
effects. Совместимые geometry-проходы продолжают объединяться в один physical
rendering pass: логические интервалы разделяются на границах draw-команд.
Общие переходы/подготовка attachments учитываются у первого прохода группы,
завершение/resolve — у последнего. Timestamp-команды не добавляют pipeline barriers
между логическими проходами. Из-за перекрытия стадий GPU интервалы соседних
проходов могут перекрываться, поэтому их сумма не обязана равняться времени кадра.
Это интервалы GPU execution, не эксклюзивная занятость конкретного шейдера.

GpuTimestampSupport сообщает valid bits и период одного тика выбранной graphics
queue. На неподдерживаемой очереди IsSupported == false, а попытка включения
вызывает ForgeException. Дельта считается с маской valid bits, затем переводится
через timestampPeriod в миллисекунды. Переполнение одного оборота поддерживается;
интервалы длиной в полный оборот счётчика или больше неоднозначны. Нулевое время
короткого прохода допустимо при недостаточной точности таймера. На кадр допускается
до 65536 профилируемых проходов и 64 MiB суммарных UTF-8 меток.

Основание Vulkan API: [timestamp queries](https://docs.vulkan.org/samples/latest/samples/api/timestamp_queries/README.html),
[чтение результатов и availability](https://docs.vulkan.org/refpages/latest/refpages/source/vkGetQueryPoolResults.html).
См. также [автоматические Pass](../automatic-passes/) и
[архитектуру исполнения](../../../../IgdrasilRuntime/Docs/render-execution/).

Код и документация подготовлены с помощью ИИ.
