---
title: Установка Rune в VS Code и Rider
order: 2
category: Guides
tags: [vscode, rider, installation, vsix, textmate]
---

## Требования

Bundled server — framework-dependent .NET 8 приложение; нужен .NET 8 Runtime
или SDK. Глобально установленный Igdrasil Engine, Vulkan device/window и Bifrost
native library не нужны. С версии 0.4.0 slangc, slangd и clang-format
на Windows/Linux автоматически загружаются в общий пользовательский кэш.
При первом запуске нужен интернет. [Автоподготовка и подсказки](../toolchain/).
Для server можно опубликовать self-contained вариант, см. [сборку](../development/).

Пакеты 0.8.0 включают актуальные контракты render attachments: `ColorNames`,
`InputTexture`, `Optional`, `Sampler`, `ColorAttachment` и exact `UInt` clear.
Обе IDE используют общие argument completion, hover, validation и target-scoped
definition/references/rename. [Точный shader API](../../../BifrostWrapper/Docs/forge/attachments/).
Версия 0.8.0 также добавляет [Property Attributes](../attributes/) и [full embedded Slang IntelliSense](../slang/), включая native diagnostics и semantic highlighting.
Textual Enum 0.8.0 поддерживает automatic indices, explicit values и общий SetEnum API: [контракт и примеры](../attributes/).
С 0.8.3 оба плагина поддерживают типы и функции объёмного рендеринга в Slang
внутри Rune. [Форматы и примеры](../../../BifrostWrapper/Docs/forge/volume-rendering/).

В 0.9.1 добавлены подсказки для `RuneTime`, `RuneDeltaTime` и `RuneFrameIndex`.
После установки пакета перезапусти Rune Language Server или IDE. Если задан
собственный `serverPath`, обнови этот сервер тоже: он заменяет bundled server.

В 0.9.2 редакторы распознают InstanceProperties и показывают типы и значения по умолчанию.
В Slang доступны подсказки полей структуры, функций GetInstanceProperties и TryGetInstanceProperties.
В объёмном проходе также доступна RuneGetVolumeDescriptorCount.
[Параметры экземпляров и привязка реализаций](../modular-programs/).

## VS Code

Для операций внутри shader bodies используются автоматически подготовленные slangd и clang-format;
настройки для обеих IDE описаны в [Slang guide](../slang/).

Артефакт: [igdrasil-rune-0.9.2.vsix](../../../artifacts/rune/igdrasil-rune-0.9.2.vsix).
Установи через Extensions → Install from VSIX либо:

~~~powershell
code --install-extension artifacts/rune/igdrasil-rune-0.9.2.vsix
~~~

Manifest: VS Code ^1.96.0; фактически проверен VS Code 1.150.0. Общий LSP client
использует vscode-languageclient 9.0.1. Поддержка `.rune` включает Rune/embedded
Slang TextMate, diagnostics, completion, hover и hierarchical symbols.
Пример настроек:

~~~json
{
  "rune.serverPath": "",
  "rune.dotnetPath": "dotnet",
  "rune.autoDownloadTools": true,
  "rune.toolchainCachePath": "",
  "rune.slangDiagnostics": true,
  "rune.diagnosticDebounce": 300,
  "rune.compilationTimeout": 10000,
  "rune.logLevel": "error",
  "rune.trace.server": "off"
}
~~~

Empty serverPath запускает bundled DLL. Для DLL используется dotnetPath; для
executable — прямой запуск без shell. Изменения compiler/debounce settings
передаются server; serverPath/dotnetPath требуют Rune: Restart Language Server.
Вывод доступен в Rune Language Server Output; protocol trace управляется
rune.trace.server. В untrusted workspace исполнение extension отключено.

Автоматического парного ввода кавычек нет, чтобы не портить triple-quoted
blocks. Snippet rune-fragment вставляет сбалансированный Fragment. Доступны
bracket matching, surrounding, comments, indentation и folding markers для
shader bodies/regions.

## Rider

Артефакт: [rune-rider-0.9.2.zip](../../../artifacts/rune/rune-rider-0.9.2.zip).
Settings → Plugins → Install Plugin from Disk, выбери ZIP и перезапусти IDE.
Нужен bundled TextMate plugin. Rune plugin регистрирует общую grammar bundle
и запускает тот же LSP для `.rune`. Настройки: Languages & Frameworks → Rune.
Доступны server executable/DLL, dotnet, slangc, diagnostics, debounce, timeout
и log verbosity. Apply перезапускает Rune server для открытых проектов.

Плагин скомпилирован против SDK и проверен в **Rider 2026.2.1,
build 262.9437.287**. Совместимость manifest ограничена 262.*; другие версии
не объявляются протестированными. Реальная проверка использовала изолированные
config/system/plugins directories, не меняя пользовательский IDE profile.

## TextMate fallback

[rune-textmate-0.9.2.zip](../../../artifacts/rune/rune-textmate-0.9.2.zip) можно
распаковать и импортировать через Settings → Editor → TextMate Bundles → Add.
Выбирай каталог с package.json и syntaxes/. Это поддерживаемый механизм
[Rider TextMate Bundles](https://www.jetbrains.com/help/rider/TextMate_Bundles.html).
Fallback даёт file association/highlighting, без diagnostics/completion/hover.

Основной Rider plugin использует публичные
[JetBrains LSP APIs](https://plugins.jetbrains.com/docs/intellij/language-server-protocol.html),
а VS Code client —
[Language Server Extension API](https://code.visualstudio.com/api/language-extensions/language-server-extension-guide).
API дополнительно проверены по установленным SDK и реальными editor tests.


## Scroll 0.8.0

Пакеты 0.8.0 также распознают .scroll (language ID scroll), содержат общую YAML-подсветку и Rune-driven completion, hover, navigation и diagnostics. Отдельный YAML extension не нужен. [Формат и API](../scroll/).

