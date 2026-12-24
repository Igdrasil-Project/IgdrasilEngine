---
title: Диагностика, source mapping и ограничения
order: 3
category: Architecture
tags: [diagnostics, source-mapping, cancellation, semantics]
---

## Координаты и уровни

RuneDiagnostic содержит Code, Severity, Message, Document, Range, Related и
IsGenerated. Range — half-open, zero-based line и UTF-16 character, как в LSP.
RuneSourceText хранит immutable snapshot и CRLF-aware offsets.

- RUNE1001..1005: triple quote, comment/string и brace boundaries.
- RUNE1100..1101: ошибки существующего parser и declaration recovery.
- RUNE2001..2005: дубликаты, default values, parameter layout/bindings и stages.
- RUNE2100: существующий ForgeRenderPipelinePlan — references, order/cycles,
  formats, sample counts, depth/stencil, load/store, read-before-store/feedback.
- RUNE2200: information о внешних ресурсах, требующих runtime bindings.
- RUNE2300: conditional warning о повторных emitted descriptor bindings.
- RUNE2301: analysis deferred за пределами поддерживаемого Forge profile.
- RUNE9000: перехваченный неожиданный отказ анализа; server продолжает работу.
- SLANG…: реальный код slangc либо SLANG0000 для неструктурированного отказа.

Полноэкранный DepthWrite с depth attachment разрешён. External On не считается
неизвестным local resource: его наличие/attachment compatibility проверяет caller
в runtime. Descriptor alias warning не утверждает ошибку живых ресурсов после
оптимизации; совместимые/unused aliases могут быть легальны.

## Source mapping

Shared parser сохраняет URI, первый исходный line embedded stage и indentation,
удалённую старым parser. Lowerer восстанавливает indentation и вставляет #line
с исходным document identity непосредственно перед пользовательским телом.
GeneratedPrefixLines отдельно описывает preamble. Stage/pass selection точная;
добавление Properties/lighting declarations не сдвигает пользовательскую ошибку.

Slang 2026.23 выдаёт scalar columns; mapper переводит их в UTF-16, включая emoji.
Поддерживаются современный error[E…] / --> file:line:column формат и прежний
file(line,column): error формат. Старый формат с Unicode от других версий Slang
отдельно не сертифицирован. Generated infrastructure failures отмечены IsGenerated
и имеют related Rune location. Synthetic fullscreen vertex stages не выдаются
за пользовательский Fragment.

Ошибки внешних shader files сохраняют document identity. Server публикует их
по исходному URI и добавляет related location в root Rune document. Открытый
external document владеет своим unsaved snapshot, который другой анализ не
перезаписывает. Unsaved overlays для произвольных Slang include/import files
не реализованы: compiler читает их с диска; для relative stage paths сохраняй
Rune file в нужном каталоге.

## Надёжность и планирование

В актуальном working tree stdout/stderr Slang уже читались параллельно. Семь
проверенных malformed shader случаев не воспроизвели исходное зависание;
неизвестная причина не объявляется доказанно установленной.

Добавлены configurable deadline/cancellation и process-tree termination.
Отдельный CompilerFixture заполняет оба pipe, запускает дочерний процесс и
зависает; tests проверяют deadline, cancellation, сохранённый stderr, отсутствие
обоих процессов и удаление конкретного temporary directory. Runtime default
deadline — две минуты, IDE default — 10 секунд на stage.

Fast syntax/semantic diagnostics выполняются отдельно от expensive Slang.
Parser и compiler имеют отдельные serial gates; typing отменяет старые snapshots.
Slang запускается после debounce. Publish сериализован с изменением state,
проверяет текущий snapshot/version и не выпускает obsolete completion.
Close отменяет work, удаляет snapshot и очищает diagnostics.

Backend кеширует только успешные stages без warnings, по selected pass/stage,
Properties/Bindings и target metadata. Header comments и изменения других pass
bodies не перекомпилируют все valid stages. File-backed/import/include и
position/time-dependent macros обходят этот кеш. Ошибки повторно проверяются,
чтобы transient compiler failures могли восстановиться. После замены Slang
toolchain без смены path перезапусти server.

## Границы возможностей

Версия 0.3.0 добавляет [embedded Slang services](../slang/): compiler-resolved
навигацию/rename, форматирование и SLANG3001 hints. Compiler errors по-прежнему
идут через runtime Slang backend; независимая диагностика slangd не является
источником ошибок Rune server.

Это не полный Slang language server: completion для generated Rune identifiers,
материалов и ресурсов. Для символов Rune доступны [formatting, definition,
references и rename](../editing/); полноценные semantic operations над локальными
Slang variables/functions в 0.3.0 доступны через [compiler service](../slang/).
Полный workspace refactoring не объявляется. TextMate обеспечивает
подсветку Slang types/functions/control flow/semantics/attributes/preprocessor.

CPU contract validation использует активный Forge profile. Некоторые legacy
property types получают conditional warnings. Сведения об actual external images,
устройствах, runtime effect registration и конфигурации разных pipelines
проверяются runtime, а не угадываются из одного файла.
