---
title: Rune — языковые инструменты
order: 0
category: Guides
tags: [rune, lsp, vscode, rider, slang]
---

Rune tooling предоставляет общую диагностику, source mapping, completion,
hover и document symbols для shader definitions без запуска движка или Vulkan.
Подсветка вложенного Slang использует официальный TextMate grammar snapshot;
компиляция — существующие Rune lowerer и Slang process wrapper движка.

- [Архитектура и аудит](./architecture/).
- [Модули, наследование и контракты](./modular-programs/).
- [Установка VS Code / Rider](./installation/).
- [Сборка, разработка и упаковка](./development/).
- [Диагностика, координаты и ограничения](./diagnostics/).
- [Форматирование, навигация и rename](./editing/).
- [Встроенный Slang и статический анализ](./slang/).
- [Автоматическая установка и подсказки Slang](./toolchain/).
- [Проверки и матрица критериев](./validation/).

Основная структура:

~~~text
Rune/
  Rune.Core/                 UTF-16 snapshots, lexer, diagnostics, source maps
  Rune.Syntax/               shared parser adapter, symbols, language facts
  Rune.Semantics/            CPU render-contract validation, editor features
  Rune.Compiler/             backend analysis contract
  Rune.Backends.Slang/       existing lowerer + isolated external compiler
  Rune.LanguageServer/       stdio JSON-RPC / LSP
  Tests/                    Syntax.Tests, Compiler.Tests, LanguageServer.Tests
  Tools/Rune.CLI/            headless check and grammar generation
  Extensions/Shared/        single Rune/Slang TextMate grammar source
  Extensions/VSCode/        language client and VSIX packaging
  Extensions/Rider/         LSP/TextMate plugin and supported import bundle
  Docs/
  Rune.sln                  standalone managed toolchain solution
~~~

Вся новая C# API использует namespace IgdrasilEngine.RuneTooling, чтобы не
конфликтовать с System.Text.Rune. Существующий RuneShaderDefinition и rendering
API сохраняют прежние namespaces.

Грамматика Rune: [синтаксис и свойства проходов](../../BifrostWrapper/Docs/rune/).
Композиция эффектов: [Scene / Previous / Output](../../BifrostWrapper/Docs/forge/post-processing/).

Изменения реализации и документации подготовлены при помощи AI.
- [Именованные render attachments, InputTexture и optional resources](../../BifrostWrapper/Docs/forge/attachments/).
- [Атрибуты Properties и validation metadata](./attributes/).
- [Scroll: декларативные экземпляры Rune, наследование, упаковка и IDE](./scroll/).
