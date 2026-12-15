---
title: Форматирование, навигация и переименование Rune
order: 3
category: Guides
tags: [rune, formatting, definition, references, rename, lsp]
---

## Команды редактора

В 0.3.0 добавлены операции внутри Slang bodies и static analysis;
см. [Slang guide](../slang/). Ниже описан базовый Rune envelope contract 0.2.0.

Начиная с пакетов 0.2.0, общий Rune Language Server предоставляет:

| Операция | VS Code, стандартная Windows раскладка | Rider, стандартная IntelliJ раскладка |
| --- | --- | --- |
| Форматирование документа | Format Document, Shift+Alt+F | Reformat Code, Ctrl+Alt+L |
| Переход к объявлению | Go to Definition, F12 | Go to Declaration, Ctrl+B |
| Поиск использований | Find All References, Shift+F12 | Find Usages, Alt+F7 |
| Переименование | Rename Symbol, F2 | Rename, Shift+F6 |

Команды также доступны через menus/actions; сочетания зависят от выбранного keymap.
Сервер не требует slangc для этих операций. Обнови extension/plugin и перезапусти
Rune server или IDE, чтобы клиент перечитал capabilities.

## Какие имена разрешаются

Индекс использует исходные UTF-16 ranges общего lexer/outline, а не глобальный
поиск совпавших слов. Область имён ограничена текущим Shader-документом:

- Properties, включая текстуры: объявление, source в `Property … -> …`, прямые
  обращения из inline shader stages.
- Aliases в Bindings, включая Engine aliases: target после `->` и обращения
  во встроенном коде. Source встроенного Engine binding не переименовывается.
- RenderTarget: объявление и `Target`, `InputColor`, `InputDepth`, `InputIds`, `InputTexture`.
- Имена attachments в `ColorNames`: объявление и named argument `InputTexture`.
  Область имени — конкретный RenderTarget, поэтому `Normal` другого target не меняется.
- Texture property и Bool availability property в `InputTexture … Optional …`.
- Pass: имя и зависимости `After`.
- Shader: само объявление имени.

Pass и RenderTarget с одинаковым именем остаются разными символами. Независимые
Rune-файлы не считаются использующими друг друга только из-за одинаковых имён.
Поиск возвращает известные ссылки в текущем документе; declaration включается
по флагу `includeDeclaration`. Не сохраняй файл для навигации: операции используют
последний открытый unsaved snapshot.

Пример: переименование свойства `Gain` в `Exposure` меняет его объявление,
`Property Gain -> Strength` и обращения `Gain` в stages. Alias `Strength`,
комментарий `// Gain` и строка `"Gain.png"` сохраняются. Переименование самого
`Strength` меняет alias declaration и его обращения, сохраняя исходное `Gain`.

## Безопасность rename

`prepareRename` возвращает исходный name range без кавычек. Итоговый WorkspaceEdit
содержит versioned TextDocumentEdit: клиент может отклонить правку, если документ
успел измениться. Сервер не записывает файлы сам.

Некорректное имя, дубликат, конфликт с существующим property/alias, reserved Rune
identifier или потенциальный захват уже существующего Slang identifier дают
ошибку с объяснением. Rune syntax errors сначала нужно исправить.

Полноценный semantic index произвольного Slang здесь не реализован. Если stage
содержит preprocessing/import, незавершённые lexical boundaries или возможное
локальное объявление с именем свойства/alias, сервер отказывается выдавать
частичное переименование этого символа. В таком stage сомнительные ссылки не
выдаются за доказанные обращения к Rune property. Члены вида `value.Gain` не
считаются прямыми обращениями к property. File-backed stages также блокируют
rename properties/aliases: внешние Slang-файлы не переписываются.

C# строки вроде `SetFloat("Gain", …)`, внешние registrations и runtime bindings
не входят в Rune index. После изменения публичного имени обнови вызывающий код.
Навигация по локальным переменным/функциям Slang и межфайловым Slang imports
требует отдельного Slang language service.

## Что делает formatter

Форматируется Rune envelope: отступы блоков, разделители между tokens и пробелы
около `=`. Используются LSP options `tabSize` и `insertSpaces`. Сохраняются порядок
деклараций, строки, комментарии, CRLF/LF, финальная newline и исходное содержимое
каждого inline Slang body. Сами Slang алгоритмы и отступы внутри shader body не
переписываются. Multiline comments сохраняют внутренний текст.

Повторное форматирование не создаёт правок. При Rune syntax errors возвращается
пустой список edits, чтобы formatter не пытался реконструировать повреждённый код.
Поддерживается весь документ; range/on-type formatting не объявлены.

## Реализация и проверки

`RuneNavigationIndex` и `RuneFormatter` общие для обоих редакторов. LSP методы:
`textDocument/formatting`, `definition`, `references`, `prepareRename`, `rename`.
В Rider используется стандартная интеграция LSP 262.*; поддержка rename доступна
в этом SDK. См. [JetBrains LSP supported features](https://plugins.jetbrains.com/docs/intellij/language-server-protocol.html).

Автотесты проверяют resolved edits, collisions/capture, aliases, comments/strings,
UTF-16, независимые namespaces, CRLF, tabs, idempotence и сохранение runtime model
шести существующих шейдеров. Проверки реальных VS Code и Rider запрашивают операции
и применяют полученные правки к документам IDE. [Отчёт](../validation/).

Изменения реализации и документации подготовлены при помощи AI.

### Модули и подсказки

В блоках `Source` самостоятельных `.runemodule` и в стадиях шейдеров работают автодополнение после точки, hover с типом и подсказка сигнатуры вызова. Сервер передаёт в slangd собственные объявления и относительные импорты модуля. При анализе стадии он также учитывает цепочку `Extends`. Свойства Rune в подсказках содержат тип, значение по умолчанию и текст `[Tooltip]`, если он задан. Диагностика, зависящая от конкретной привязки контракта, проверяется в исполняемом шейдере.
