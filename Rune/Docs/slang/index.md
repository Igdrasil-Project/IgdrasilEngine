---
title: Встроенный Slang — форматирование, символы и статический анализ
order: 4
category: Guides
tags: [rune, slang, formatting, navigation, references, rename, static-analysis]
---

## Установка и настройки

Начиная с IDE packages 0.3.0, команды Format Document/Reformat Code, Go to
Definition/Declaration, Find References/Usages и Rename работают внутри inline
Vertex/Fragment/Compute/Geometry bodies. Их предоставляет общий Rune server,
поэтому отдельная реализация семантики для VS Code и Rider не нужна.

С версии 0.4.0 Slang 2026.23 и clang-format 21.1.7 подготавливаются
автоматически: [установка, кэш и подсказки](../toolchain/). Ручные пути ниже
нужны только для использования собственного toolchain.

VS Code settings:

~~~json
{
  "rune.slangCompilerPath": "D:/Tools/slang/bin/slangc.exe",
  "rune.slangLanguageServerPath": "D:/Tools/slang/bin/slangd.exe",
  "rune.clangFormatPath": "C:/Program Files/LLVM/bin/clang-format.exe",
  "rune.slangLanguageServices": true,
  "rune.slangDiagnostics": true,
  "rune.staticAnalysis": true,
  "rune.compilationTimeout": 15000
}
~~~

Пустой slangLanguageServerPath ищет slangd рядом с явно заданным slangc либо
в PATH. На Linux используй соответствующие Linux executables. В Rider те же
поля и переключатели находятся в Settings → Languages & Frameworks → Rune.

- slangLanguageServices включает embedded navigation/rename/formatting.
- slangDiagnostics включает ошибки типов/имён и warnings от runtime compiler.
- staticAnalysis добавляет informational hints о неиспользуемых locals/parameters.
  Этот переключатель не отключает compiler errors.
- compilationTimeout ограничивает Slang editor operation, включая ожидание
  очереди и несколько stage requests. При timeout/cancellation процесс slangd
  завершается, а следующий запрос может запустить его заново.

Без native tools можно отключить slangLanguageServices/slangDiagnostics и
продолжать использовать Rune envelope features из [editing guide](../editing/).

## Разрешение символов

Для каждого stage создаётся отдельная временная Slang translation unit. Она
содержит preamble настоящего Rune lowerer: свойства/aliases материала, доступные
camera/light/input helpers. Authored body сохраняет исходные offsets, а generated
locations доступны только для чтения. Временный файл не выдаётся за исходный Rune.

Slang 2026.23 предоставляет definition, но не native references/rename LSP
requests. Поэтому Rune запрашивает у slangd определения одноимённых tokens и
сопоставляет **URI и range объявления**, а не только spelling. Так различаются
затенённые locals, параметры разных функций и перегрузки. Results кешируются
для текущей translation unit и сбрасываются после изменения source.

Например, rename внешнего local меняет только его declaration/use:

~~~slang
float local = 1;
{
    float local = 2; // Другое объявление; оно сохраняется.
    local++;
}
return local;
~~~

Функции в разных Pass/stages не считаются одним символом: это отдельные
компиляции. Комментарии и string literals не входят в индекс ссылок. Кодеки путей
учитывают percent-encoded Windows drive colon от slangd; positions — UTF-16,
включая emoji. Rename выдаёт versioned edits к исходному Rune snapshot.

External Slang files могут быть destination перехода к определению; их содержимое
и generated preamble не переписываются через embedded rename. Для file-based Rune
документов каталог исходного файла добавляется в Slang search paths. Произвольные
unsaved include overlays не реализованы.

## Форматирование

Rune formatter сначала оформляет envelope. Для каждого embedded body slangd
вызывает настоящий clang-format в отдельной body-only projection: generated
preamble не форматируется и не влияет на отступ первой строки. Затем body
вкладывается в Rune блок с tabSize/insertSpaces. Сохраняются CRLF/LF, строковые
литералы и порядок деклараций; clang-format может переносить комментарии.
Новый документ проверяется общим Rune
parser до выдачи правки. Повторный запуск должен возвращать пустой список edits.

Это форматирование всего документа, включая shader bodies. Range/on-type
formatting не объявлены. При отсутствии clang-format сервер возвращает понятную
ошибку с именем настройки, а не утверждает, что body был отформатирован.

## Статический анализ

Ошибки синтаксиса/типов, неизвестные идентификаторы и compiler warnings проверяются
существующим Slang compiler backend с тем же lowering, что использует движок.
Они отображаются в исходных Rune ranges и обновляются после unsaved edits.
Проверка не запускает игру или Vulkan.

Дополнительный SLANG3001 — informational hint для неиспользуемой локальной
переменной/параметра. Кандидатное объявление подтверждается hover/semantic identity
slangd; реальные uses разрешаются компилятором. Поля структур и глобальные shader
resources не выдаются за locals, а обращения к одноимённому затенённому объявлению
не считаются uses другого символа. Для предсказуемого времени проверяются до 128
простых typed declarations на stage. Сложные декларации и preprocessing могут
пропускаться; это не полный whole-program analyzer или security audit.

Выполнение request/analysis асинхронно: stdin продолжает принимать document edits
и cancellation. Obsolete snapshots не публикуются. Закрытие документа освобождает
его projections; завершение сервера убирает собственный временный каталог.

## Границы безопасного rename

- entry point main не переименовывается: его имя задаётся runtime contract.
- Существующее имя в translation unit, reserved identifier или возможный capture
  отклоняются. Проверка намеренно консервативна и может запретить даже легальное
  совпадение в независимой области.
- Preprocessor/macro-dependent renames и функции с отдельными prototypes
  отклоняются, чтобы не выдавать частичную правку.
- Неоднозначные unresolved symbols и внешние/generated declarations остаются
  read-only. Некоторые unused complex declarations без доступного semantic target
  могут не поддерживать rename.
- C# строковые имена, entry-point registration и external Slang modules не
  переписываются. Full workspace Slang refactoring не объявляется.

Подсветка и Rune completion остаются общими; это не копия полного Slang parser.
Используются [Slang language service](https://github.com/shader-slang/slang/tree/v2026.23/source/slang/language-server)
и [LLVM clang-format](https://clang.llvm.org/docs/ClangFormat.html).
Сборка и фактические результаты: [validation](../validation/).

Изменения реализации и документации подготовлены при помощи AI.
