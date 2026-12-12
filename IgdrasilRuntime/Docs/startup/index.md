---
title: Первый кадр, экран загрузки и кеш шейдеров
order: 7
category: Guides
tags: [startup, loading, shaders, cache]
related-api:
  - IgdrasilEngine.Engine.Runtime.GameApplication
  - IgdrasilEngine.Engine.Igdrasil
  - IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation.VulkanShaderCompilerLibraryFactory
  - IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation.VulkanSlangShaderCompiler
---

## Первый кадр и свой визуал

После создания Forge-контекста, окна и источника ввода приложение показывает
загрузочный кадр **до** вызова Loaded / Igdrasil.OnLoad. По умолчанию это тёмная
заливка ForgeView. Время создания самого Vulkan-контекста в эту фазу не входит.

Подпишись до Run / Igdrasil.Start, чтобы изменить визуал:

~~~csharp
using IgdrasilEngine.Engine.Runtime;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

using var game = new GameApplication();
game.LoadingRendering += (frame, elapsedSeconds) =>
{
    frame.SetView(new ForgeView { ClearColor = new(.025f, .035f, .06f, 1) });
    // Здесь можно рисовать своим заранее подготовленным Forge material/mesh.
    // frame принадлежит приложению: не вызывай Present или Dispose.
};
game.Loaded += () =>
{
    var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(
        compilationWait: game.PumpLoadingFrame, slangCompilerPath: null);
    // Создавай Rune render pipelines с этим compiler.
    // Между другими длительными шагами загрузки вызывай game.PumpLoadingFrame().
};
game.Run();
~~~

Для статической точки входа используй Igdrasil.OnLoadingRendering и передай
Igdrasil.Application!.PumpLoadingFrame в фабрику компилятора. Graphics и Window
доступны в LoadingRendering, но Igdrasil.Assets создаётся только перед OnLoad:
первый загрузочный кадр не должен зависеть от ещё не загруженных игровых ассетов.
Ресурсы собственного визуала освобождай в Closing / OnClose.

PumpLoadingFrame обрабатывает события окна и перерисовывает загрузочный кадр
примерно до 60 раз в секунду. Его нужно вызывать с потока приложения. Вложенный
вызов из LoadingRendering и вызов вне загрузки ничего не делают. Закрытие окна
прерывает загрузку через OperationCanceledException с обычным освобождением
ресурсов. Исключения визуала/компиляции не скрываются.

Во время загрузки нет ECS-обновлений, игровых Rendering/FramePresented и
продвижения PresentedFrames. Отдельно доступны IsLoading,
LoadingFramesPresented и LoadingDuration. Аргумент float в LoadingRendering —
прошедшее время загрузки в секундах, а не delta игрового кадра.

Это кооперативная загрузка: callback компилятора поддерживает окно во время
ожидания slangc. Произвольный долгий синхронный импорт или загрузка файла между
вызовами PumpLoadingFrame по-прежнему занимает поток приложения. CPU-подготовку
можно отдельно переносить в задачи, но создание Forge GPU-ресурсов должно
оставаться на потоке приложения.

## Постоянный кеш SPIR-V

Кеш включён по умолчанию в VulkanSlangShaderCompiler и фабрике Vulkan.
Самодостаточные inline-стадии Slang, включая пониженный Rune, сохраняются после
успешной компиляции. При совпадении исходника, стадии, entry point, профиля,
оптимизации и отпечатка установленного Slang процесс компилятора не запускается.
Отпечаток учитывает пути, размеры и время изменения файлов toolchain.

Стандартные каталоги: .cache/igdrasil-shaders-v1 рядом с приложением и резервный
LocalApplicationData/IgdrasilEngine/Shaders-v1. Если каталог недоступен или запись
повреждена, выполняется обычная компиляция. Запись атомарная; проверяются ключ,
заголовок SPIR-V и SHA-256 содержимого. Ошибки компиляции не кешируются.

Файловые исходники, include/import, IncludeDirectories и debug compilation
обходят кеш, пока нет полного учёта зависимостей. Это предотвращает использование
устаревшего SPIR-V после изменения подключаемого файла. Кеш требует установленного
Slang для проверки toolchain; для доставки игры без Slang используй существующую
прекомпиляцию ассетов сборщиком.

В новой перегрузке CreateForgeCompiler можно задать cacheDirectory и
cacheEnabled: false. Старые вызовы фабрики остаются совместимыми. Для диагностики
экземпляр VulkanSlangShaderCompiler предоставляет CacheHits и CompilerInvocations.
Кеш можно удалить при закрытом приложении: он восстановится при следующем запуске.

См. [игровой цикл Forge](../) и [расписание рендера](../render-execution/).
Результаты Windows/Linux и границы замеров: [проверки](./validation/).

Изменения реализации и документации подготовлены при помощи AI.
