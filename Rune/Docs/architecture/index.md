---
title: Аудит и архитектура Rune tooling
order: 1
category: Architecture
tags: [parser, syntax, semantics, compiler, dependencies]
---

## Embedded Slang в 0.3.0

RuneLanguageServer содержит клиент отдельного slangd process и SlangProjection
для каждого inline stage. Semantic projection использует preamble настоящего
lowerer; body-only projection предназначена для clang-format. Точные offsets
возвращают definition/reference/rename edits в исходный Rune snapshot.
Собственного Slang type checker нет: references разрешаются по compiler definition
identity. Статические ошибки проверяет существующий SlangAnalysisBackend;
reference-based unused hints используют slangd.

Editor requests выполняются отдельно от stdio receive loop, поддерживают
cancellation/deadline и versioned edits. Ни parser, ни API clients IDE не
инициализируют graphics. [Контракт и ограничения](../slang/).

## Исходное состояние

RuneShaderDefinition в BifrostWrapper/Shaders/Rune/Syntax — построчный строгий
парсер. Он создаёт ShaderPropertyDefinition, ShaderBindingDefinition,
ShaderRenderTargetDefinition и ShaderPassDefinition/ShaderStageDefinition.
Graphics enums и GetOptions связаны с существующим Forge contract API.
Поэтому физическое перемещение всех этих типов в новый независимый assembly
потребовало бы отдельной миграции публичного runtime API.

До tooling у парсера не было source ranges/recovery; некоторые незавершённые
blocks могли дойти до EOF без ошибки, а комментарии с // внутри quoted strings
обрабатывались как обычные line comments. Понижение уже было управляемым и
не требовало Graphics: RuneSemanticToSlangLowerer создаёт preamble, а
VulkanSlangShaderCompiler запускает внешний slangc. CPU-проверки scheduling и
parameter layout уже существовали в ForgeRenderPipelinePlan/ForgeParameterLayout.

План реализации: общий lexical/location слой → recovery adapter существующего
парсера → повторное использование CPU validators/lowering → ограниченный
процесс компилятора → standalone LSP → два IDE clients и общая TextMate grammar.
P2 formatting/rename/references не включались в реализацию.

## Общий парсер

Rune.Core не зависит от движка. Его lexer различает Rune strings/comments,
скобки и непрозрачные embedded stage regions. BifrostWrapper использует этот же
lexer для strict parsing, comment masking и location metadata.

Rune.Syntax вызывает тот же RuneShaderDefinition.ParseWithSourceLocations.
При ошибке декларации адаптер маскирует одну строку и повторно запускает общий
парсер, сохраняя numbering. При незавершённых braces/triple quotes возможно
получение временного repaired model для completion; diagnostics остаются
ошибками, backend такой snapshot не компилирует. Recovery ограничен 64 попытками.
Это не вторая реализация Rune declaration grammar.

Прежний Parse остаётся строгим и сохраняет точный тип FormatException для
существующих callers/packer. Новый location API выдаёт RuneSyntaxException,
наследующий FormatException, с zero-based Line. Models и source-only maps
доступны runtime и tools; source metadata исключена из serialized artifacts.

## Зависимости и границы

~~~mermaid
flowchart TD
  Wrapper[BifrostWrapper: common parser/models/lowering] --> Core[Rune.Core]
  Syntax[Rune.Syntax] --> Wrapper
  Syntax --> Core
  Semantics[Rune.Semantics] --> Syntax
  Compiler[Rune.Compiler] --> Semantics
  Backend[Rune.Backends.Slang] --> Compiler
  Backend --> Vulkan[BifrostVulkan: existing slangc process wrapper]
  Vulkan --> Wrapper
  Server[Rune.LanguageServer] --> Backend
  CLI[Rune.CLI] --> Backend
  Runtime[IgdrasilRuntime] --> Wrapper
~~~

Runtime не зависит от language server или IDE clients. Анализ использует только
managed model/layout/schedule APIs и не вызывает ForgeContext.CreateVulkan,
OpenWindow, native Slang или game loader. Headless процессы проверены отдельно.

Shared tests сначала находятся в центральном IgdrasilProjectTests. Три проекта
Rune/Tests связывают эти же source files, поэтому headless SDK-тесты не создают
вторую реализацию сценариев и не требуют полного native rendering test host.
CompilerFixture — отдельный управляемый процесс для воспроизводимого hang/flood
и проверки уничтожения дочерних процессов.

## Единое определение IDE поведения

RuneLanguageFacts использует реальные runtime enums и совместную таблицу
директив/описаний. RuneGrammarGenerator создаёт Shared/rune.tmLanguage.json,
language-configuration.json и language-facts.json. Оба IDE пакета копируют их.
Новая Rune syntax меняется в общем парсере; затем обновляются language facts,
регенерируется grammar и запускаются общие tests. Отдельных VS Code/Rider
парсеров, semantic analyzers или полных Slang language servers нет.

Embedded completion извлекает реально сгенерированные declarations текущего
pass/stage из RuneSemanticToSlangLowerer. Например, compute RuneStore не
предлагается в fragment stage, а depth helpers зависят от InputDepth/DepthTexture.

Официальная Slang grammar не изменена; источник, hash и лицензии указаны в
[third-party notices](../../Extensions/Shared/THIRD-PARTY-NOTICES.md).
