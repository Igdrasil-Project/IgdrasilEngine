---
title: Сборка и разработка Rune tooling
order: 4
category: Guides
tags: [build, tests, packaging, language-server]
---

## Managed solution и tests

Из корня IgdrasilEngine, с .NET SDK, поддерживающим net8.0:

~~~powershell
dotnet build Rune/Rune.sln -c Release
$env:IGDRASIL_TEST_SLANGC = 'D:/Tools/slang/bin/slangc.exe'
dotnet test Rune/Rune.sln -c Release --no-build
dotnet run --project Rune/Tools/Rune.CLI -c Release -- check Rune/Tests/Assets/lit.rune --slang $env:IGDRASIL_TEST_SLANGC
~~~

Tests не требуют game window, Vulkan или native Bifrost. Compiler tests требуют
настоящий slangc для backend cases; без IGDRASIL_TEST_SLANGC эти cases явно
пропускаются. Process-lifetime fixture собирается автоматически. Центральный
IgdrasilProjectTests также включает эти же тесты и пригоден для engine regression.

Embedded Slang tests требуют slangd рядом с IGDRASIL_TEST_SLANGC, а также
clang-format в PATH. RUNE_TEST_SLANGD и RUNE_TEST_CLANG_FORMAT задают overrides.
Полный suite проверялся с обоими Slang executables и formatter, без пропусков.

CLI check выводит structured JSON diagnostics; exit 0 означает отсутствие errors,
exit 1 — ошибки, exit 2 — неверную команду. --syntax-only отключает внешний
компилятор. Language server запускается отдельно:

~~~powershell
dotnet run --project Rune/Rune.LanguageServer -c Release --no-build
~~~

Это stdio LSP, не interactive CLI: stdin/stdout предназначены только для
Content-Length JSON-RPC сообщений. Human-readable logs идут в stderr.

## Grammar и VSIX

~~~powershell
dotnet run --project Rune/Tools/Rune.CLI -c Release -- generate-grammar Rune/Extensions/Shared
dotnet publish Rune/Rune.LanguageServer -c Release --self-contained false -o Rune/Extensions/VSCode/server
Push-Location Rune/Extensions/VSCode
npm.cmd ci --no-audit --no-fund
npm.cmd run prepare-shared
node test/grammar.cjs
$env:RUNE_TEST_SLANGC = $env:IGDRASIL_TEST_SLANGC
node test/run.cjs
npm.cmd run package
Pop-Location
~~~

Артефакт: artifacts/rune/igdrasil-rune-0.9.1.vsix. npm dependency versions
зафиксированы package-lock.json. prepare-shared копирует единую grammar и все
upstream notices/licenses. Third-party Slang grammar остаётся unmodified snapshot.
Не редактируй generated copies в VSCode/syntaxes или Rider/build.

VS Code Run Extension configuration находится в Extensions/VSCode/.vscode.
Автоматический editor test использует установленный Code.exe, отдельные
artifacts/rune-vscode-test user-data/extensions/workspace directories и реальные
VS Code completion/hover/symbol/diagnostic commands. RUNE_VSCODE_EXECUTABLE
позволяет выбрать другой executable. Это не mock language-client test.

## Rider ZIP и настоящий editor test

~~~powershell
Rune/Extensions/Rider/build.ps1 -RiderHome D:/JetBrains/Rider
Rune/Extensions/Rider/test-ide.ps1 -RiderHome D:/JetBrains/Rider -SlangCompilerPath $env:IGDRASIL_TEST_SLANGC
~~~

build.ps1 использует javac из целевого Rider SDK/JBR, проверенные LSP и TextMate
APIs, публикует общий server и создаёт artifacts/rune/rune-rider-0.9.1.zip
и rune-textmate-0.9.1.zip. Build platform для этих scripts — Windows PowerShell.
Plugin targets Rider 262.*; новый IDE требует отдельной API/compatibility проверки.

test-ide.ps1 разворачивает release ZIP в изолированный profile и отдельный
**test-only plugin**. Тест открывает настоящий editor, проверяет TextMate scopes,
LSP start, completion/hover/symbol responses и реальные editor diagnostics,
пишет artifacts/rune-rider-test/report.txt и закрывает свой IDE process.
Test-only classes не попадают в распространяемый Rune plugin. Пользовательские
Rider config/plugins/system directories не изменяются.
Каждый запуск получает собственный run-* profile под artifacts/rune-rider-test;
итоговый report дополнительно копируется в artifacts/rune-rider-test/report.txt.
Onboarding/promo dialogs отключаются только в этих disposable profiles.

## Self-contained и Linux

~~~powershell
dotnet publish Rune/Rune.LanguageServer -c Release -r win-x64 --self-contained true -o artifacts/rune/language-server-win-x64
dotnet publish Rune/Rune.LanguageServer -c Release -r linux-x64 --self-contained true -o artifacts/rune/language-server-linux-x64
~~~

Укажи полученный executable в serverPath; при self-contained launch dotnet host
не требуется. Эти команды — поддерживаемый способ отдельной сборки; конкретные
опубликованные/протестированные artifacts перечислены в [validation](../validation/).
Framework-dependent Linux server также проверен через WSL обычным stdio-протоколом
без DISPLAY/Xvfb/graphics initialization.

## Изменение языка

1. Меняй общий RuneShaderDefinition parser и runtime enums/models.
2. При необходимости обновляй RuneLanguageFacts и descriptions.
3. Регенерируй Shared grammar/configuration.
4. Добавляй canonical tests в IgdrasilProjectTests и соответствующий linked
   headless test project.
5. Проверяй runtime compilation/packer regression и оба IDE clients.

Completion derives generated names from the real lowerer; отдельные IDE списки
Rune built-ins обновлять не нужно. Форматы сообщений LSP основаны на
[LSP 3.17 specification](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/).

