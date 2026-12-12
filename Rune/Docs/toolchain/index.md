---
title: Автоматические инструменты и подсказки Slang
order: 6
category: Guides
tags: [toolchain, slangc, slangd, clang-format, completion, vulkan]
---

## Первый запуск

В расширениях 0.4.0 `autoDownloadTools` включён по умолчанию. Открой `.rune`:
общий Rune server найдёт установленные инструменты или скачает недостающие
`slangc`, `slangd` и `clang-format`. Права администратора, Python/pip, Vulkan SDK
и изменения PATH не требуются. Нужен .NET 8 Runtime/SDK для самого server.
Первому скачиванию нужен интернет; завершённый кэш используется без сети.

Загрузка выполняется в фоне. Rune syntax, outline, completion и быстрые
проверки работают во время подготовки; compiler operations ждут её завершения.
IDE показывает preparation progress, если клиент поддерживает LSP work-done
progress. При ошибке есть сообщение с причиной; повторить можно через
**Rune: Restart Language Server** в VS Code или Apply настроек Rune в Rider.

## Настройки обеих IDE

В VS Code: Settings → Rune. В Rider: Languages & Frameworks → Rune.
Стандартные настройки не требуют путей:

~~~json
{
  "rune.autoDownloadTools": true,
  "rune.toolchainCachePath": "",
  "rune.slangCompilerPath": "slangc",
  "rune.slangLanguageServerPath": "",
  "rune.clangFormatPath": "clang-format"
}
~~~

Явный executable имеет приоритет; неверный явно заданный путь выдаёт ошибку,
а не заменяется загрузкой. Автоматический поиск учитывает PATH, slangd рядом
со slangc и VULKAN_SDK для compiler. `autoDownloadTools: false` отключает
автоматическую подготовку в LSP: настрой установленные инструменты вручную.
`toolchainCachePath` меняет общий каталог, в том числе для переносного окружения;
переменная `RUNE_TOOLCHAIN_CACHE` задаёт его standalone server.

Общий кэш по умолчанию:

- Windows: `%LOCALAPPDATA%/Igdrasil/Rune/toolchains`.
- Linux: `$XDG_CACHE_HOME/igdrasil/rune/toolchains`, иначе
  `~/.cache/igdrasil/rune/toolchains`.

Версии закреплены в `Rune.LanguageServer/toolchain.json`:
[Slang 2026.23](https://github.com/shader-slang/slang/releases/tag/v2026.23) и
[clang-format 21.1.7](https://pypi.org/project/clang-format/21.1.7/).
Каталог содержит Windows/Linux x64 и arm64; выбор соответствует архитектуре
процесса .NET. Linux требует glibc: x64 от 2.27, arm64 от 2.28; musl/Alpine
не входят в этот набор. Исполнение ARM64 требует отдельной проверки на ARM64.

Скачивается полный Slang ZIP с библиотеками и лицензиями; clang-format извлекается
из pinned wheel как самостоятельный native executable, без запуска Python.
Проверяются SHA-256 и размер. Установка атомарная, с межпроцессной блокировкой,
проверкой путей архива и ограничением размеров; неоконченный кэш не считается
готовым. Расширения не скачивают исполняемый код из проекта/workspace.

Для предварительного наполнения кэша standalone server принимает JSON в stdin:

~~~powershell
'{"toolchainCachePath":"D:/Tools/RuneCache"}' | dotnet Rune.LanguageServer.dll --prepare-toolchain
~~~

В stdout выводятся найденные пути JSON, ход подготовки идёт в stderr.

## Подсказки внутри шейдеров

Встроенный язык — **Slang для Vulkan/SPIR-V**. В Vertex/Fragment/Compute/Geometry
доступны completion локальных символов, функций, overloads и членов типов от
slangd; hover показывает тип/документацию, signature help — аргументы вызова.
Completion item resolve подгружает описание выбранного варианта.
Все positions/edits переводятся обратно в исходный Rune, включая UTF-16.
Автоимпорт, затрагивающий generated preamble, не применяется.

Дополнительно есть офлайн-подсказки типов, keywords, `SV_*` semantics и snippets:
`vk::binding`, `vk::location`, `numthreads`, `shader`, `function`. Их можно вызвать
через Ctrl+Space. Generated Rune helpers и Properties также остаются в списке.
Поддержка snippets зависит от IDE; клиент без неё получает обычный текст.
Vulkan binding требует согласования с зарезервированными Forge bindings;
`numthreads` должен соответствовать `Pass Threads`.

Проверки, форматирование и ограничения rename описаны в [Slang guide](../slang/).
Изменения реализации и документации подготовлены при помощи AI.
