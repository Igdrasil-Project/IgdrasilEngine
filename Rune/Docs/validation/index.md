---
title: Проверки Rune tooling и критерии приёмки
order: 5
category: Validation
tags: [rune, tests, vscode, rider, linux, acceptance]
---

## Версия 0.4.0: автоматические инструменты и подсказки

Проверено 2026-12-12. Реальное исполнение native tools проверено на Windows x64
и Debian/WSL Linux x64; Windows/Linux ARM64 есть в pinned каталоге, но исполнение
на ARM64 не проверялось. VS Code 1.150.0 и Rider 2026.2.1 / 262.9437.287
проверены на Windows, с общим кэшем и без ручных путей к shader tools.

| Проверка | Результат / доказательство |
| --- | --- |
| Headless Rune solution | 85/85, без пропусков: Syntax 37, Compiler 24, LanguageServer 24. `artifacts/rune-auto-all-tests-final.log` |
| Обычная сборка IgdrasilProjectTests и targeted regression | 99/99, без пропусков и исключённых source files. Rune/toolchain/navigation/compiler, shader definitions, PackerTests, ForgeMaterialCompilerTests. `artifacts/rune-auto-engine-tests-final.log` |
| Чистая установка Windows x64 | Оба pinned архива скачаны, SHA-256/размеры проверены, Slang с библиотеками и clang-format установлены примерно за 11 секунд. `artifacts/rune-auto-cold-check.log`; повторный discovery из кэша: `artifacts/rune-auto-install-win-warm.log` |
| Чистая установка Linux x64 | Полный Slang ZIP и clang-format wheel автоматически подготовлены и исполнены. `artifacts/rune-auto-install-linux.log` |
| Linux protocol regression | 16/16, без пропусков, реальные установленные Linux slangc/slangd/clang-format. `artifacts/rune-auto-linux-tests.log`; дополненная проверка vector-member completion: `artifacts/rune-auto-linux-completion-final.log` |
| Автодополнение/hover/signature help | Compiler function completion и resolve, typed local hover, параметры overloads, vector members, Vulkan attribute snippets; source mapping и UTF-16 сохранены |
| Установщик | Проверены SHA failure, traversal, missing explicit override, одновременные установки и повторное offline использование без HTTP |
| Подготовка без блокировки | Duplex LSP test удерживает ответ work-done progress create; Rune/Slang fallback completion отвечает до завершения подготовки |
| Реальный VS Code | Native completion и signature provider, auto-discovery из кэша, editor diagnostics, formatting/rename/static hints. `artifacts/rune-auto-vscode.log` |
| Реальный Rider | Native LSP completion/signature, auto-discovery из кэша, TextMate, actual editor diagnostics/edits. `artifacts/rune-auto-rider.log` |
| Пакеты | VSIX и Rider/TextMate ZIP 0.4.0. SHA сервера в обоих пакетах совпадает с текущей сборкой, autoDownloadTools по умолчанию true. `artifacts/rune-auto-package-verification.log` |

Первому скачиванию нужен доступ к GitHub releases и files.pythonhosted.org;
тесты архивов и повторная подготовка используют завершённый кэш без сети.
.NET 8 Runtime/SDK требуется отдельно. [Установка и ограничения](../toolchain/).

## Версия 0.3.0: embedded Slang и статический анализ

Проверены Slang 2026.23 / clang-format 21.1.7, VS Code 1.150.0 и Rider
2026.2.1 / build 262.9437.287 на Windows; общий server также испытан в Debian/WSL.
Native Slang tools/formatter используются из отдельного toolchain, а не включаются
в VSIX/ZIP. [Настройка и ограничения](../slang/).

| Критерий / команда | Статус | Доказательство |
| --- | --- | --- |
| `dotnet test Rune/Rune.sln -c Release --no-restore` | PASS | 76/76, без пропусков: Syntax 37, Compiler 24, LanguageServer 15. `artifacts/rune-slang-all-tests.log`, TRX в `artifacts/rune-slang-results/` |
| Центральный IgdrasilProjectTests, targeted regression | PASS | 90/90, без пропусков. Полный test project собран без исключённых source files. RuneEmbeddedSlang, RuneNavigation, RuneLanguage, RuneCompiler, RuneShaderDefinition, PackerTests, ForgeMaterialCompilerTests. `artifacts/rune-slang-engine.log`, TRX в `artifacts/rune-slang-engine-results/` |
| Linux publish и protocol tests через WSL | PASS | 15/15, без пропусков. Настоящие Linux slangd/slangc/clang-format; без Vulkan/Xvfb. `artifacts/rune-slang-linux.log` |
| Definition/reference/rename locals | PASS | Compiler declaration identity, shadowing, параметры, independent stages, комментарии, UTF-16 с emoji, компактное `1-local` |
| Function overloads и rename из declaration/use | PASS | Меняется выбранная перегрузка; другая сохраняется. Prototype-dependent rename отклоняется без частичного edit |
| Slang formatting | PASS | Настоящий clang-format, body-only projection, CRLF/LF, idempotence; шесть forward/Lit/SSR/SSCS/unlit/compute fixtures сохраняют expressions/literals/token order |
| Static analysis | PASS | Source-mapped compiler errors обновляются после unsaved edits; SLANG3001 unused-local hints учитывают shadowing и не считают поля структур locals |
| Cancellation/recovery | PASS | `$/cancelRequest` возвращает cancellation; следующий semantic request проходит; compiler timeout/failure tests также сохранены |
| Реальный VS Code | PASS | Provider commands, actual edits в editor, local/function rename, shadowing, Slang formatting и unused hints. `artifacts/rune-slang-vscode-final.log`, marker `VSCODE_EMBEDDED_SLANG_OK` |
| Реальный Rider | PASS | Release ZIP в новом isolated profile, native LSP client и реальные editor documents. Definition/usages, applied local/function rename, formatting, static hints. `artifacts/rune-slang-rider-final.log`, `artifacts/rune-rider-test/report.txt` |
| Установочные пакеты 0.3.0 | PASS | VSIX и Rider ZIP содержат одинаковые финальные server/Core DLL по SHA-256; server, grammar и notices присутствуют. `artifacts/rune-slang-vsix-package.log` |

Скачать [VSIX 0.3.0](../../../artifacts/rune/igdrasil-rune-0.3.0.vsix) и
[Rider ZIP 0.3.0](../../../artifacts/rune/rune-rider-0.3.0.zip).
Counts overlapping suites не складываются. Другие desktop IDE/ОС, весь repository
suite без фильтра и новая сборка native Bifrost — NOT EXECUTED в этой задаче.
Алгоритмы рендера не менялись.

Статические ошибки проверяет существующий runtime Slang compiler backend;
slangd отвечает за semantic identities и reference-based hints. Независимая
фоновая диагностика slangd не объявляется проверенным источником ошибок.
Внешние/generated файлы, macro-dependent и separate-prototype renames защищены
от частичных изменений. Native tools не устанавливались в пользовательские IDE
profiles; Linux formatter для теста извлечён из локального wheel в artifacts.

## Версия 0.2.0: форматирование и операции над символами

Общий server объявляет `documentFormattingProvider`, `definitionProvider`,
`referencesProvider` и `renameProvider.prepareProvider`. Для обеих IDE используются
те же `RuneNavigationIndex` и `RuneFormatter`. [Возможности и границы](../editing/).

| Проверка | Статус | Результат / лог |
| --- | --- | --- |
| `dotnet test Rune/Rune.sln -c Release --no-restore` | PASS | 62/62: Syntax 37, Compiler 24, LanguageServer 1; `artifacts/rune-navigation-all-tests.log`, TRX в `artifacts/rune-navigation-results/` |
| Центральный IgdrasilProjectTests, targeted filter | PASS | 76/76; RuneNavigation, RuneLanguage, RuneCompiler, RuneShaderDefinition, PackerTests, ForgeMaterialCompilerTests. Полный test project собран без исключённых source files. `artifacts/rune-navigation-engine.log` |
| Linux publish и расширенный stdio protocol test через WSL | PASS | 1/1; definition/references/prepareRename/versioned rename/formatting; `artifacts/rune-navigation-linux.log` |
| Реальный VS Code 1.150.0 | PASS | Стандартные execute-provider commands, применение WorkspaceEdits к документу; `artifacts/rune-navigation-vscode.log`, marker `VSCODE_ACTUAL_EXTENSION_HOST_OK` |
| Реальный Rider 2026.2.1 / 262.9437.287 | PASS | Release ZIP в новом config/system/workspace profile; definition/references/prepareRename/rename/formatting через настоящий IDE LSP client, применение edits к реальному editor document; `artifacts/rune-navigation-rider-final3.log`, `artifacts/rune-rider-test/report.txt` |
| TextMate grammar regression | PASS | `TEXTMATE_RUNE_SLANG_BOUNDARIES_OK` |
| VSIX 0.2.0 packaging | PASS | `artifacts/rune-navigation-vsix-package.log`; README, server, grammar и licenses в пакете |

Новые unit cases проверяют properties/aliases/targets/pass dependencies,
раздельные namespaces и документы, точные UTF-16 ranges, comments/strings/member
exclusion, rename collisions/capture/shadowing/preprocessing, CRLF/tabs,
formatter idempotence и неизменность runtime model шести shader fixtures.
Central/headless suites пересекаются; их counts не складываются.

Rider harness создаёт новый profile на каждый запуск, отключает только тестовые
first-run onboarding/promo windows и использует editor конкретного fixture file,
а не потенциально отсутствующий/другой selected editor. Нормальные пользовательские
IDE profiles не изменяются. Клавиатурные shortcut actions Rider не автоматизировались:
проверены настоящий IDE client, стандартные LSP APIs SDK и применение правок в editor.

Скачать [VSIX 0.2.0](../../../artifacts/rune/igdrasil-rune-0.2.0.vsix) и
[Rider ZIP 0.2.0](../../../artifacts/rune/rune-rider-0.2.0.zip).
Дальнейшие таблицы сохраняют результаты исходного этапа 0.1.0; его P2 omissions
не описывают новые Rune editing capabilities.

## Исходный этап 0.1.0: проверенное окружение

Дата: 11 декабря 2026. Проверялся текущий working tree без просмотра Git history
или commit diffs. Реализация и этот отчёт подготовлены при помощи AI.

- Windows x64, .NET 8 target framework, Slang 2026.23.
- VS Code 1.150.0: настоящий Extension Host, отдельный user-data/extensions profile.
- Rider 2026.2.1, build 262.9437.287, bundled JBR 25: настоящий IDE process,
  отдельные config/system/plugins/log directories.
- Linux x64: Debian/WSL, .NET host и Linux Slang 2026.23, настоящий stdio server.
  Ни DISPLAY/Xvfb, ни Vulkan, ни native Bifrost не нужны для language analysis.

LSP и TextMate APIs Rider проверены по установленному SDK, затем plugin собран
его javac и испытан в самом IDE. Rider test устанавливает именно release ZIP
и отдельный test-only plugin. Test-only классы отсутствуют в распространяемом JAR.
DLL общего сервера в Rider ZIP и VSIX server directory совпадают по SHA-256.

## Сборки и запуски

Все перечисленные завершённые команды вернули exit code 0. Пути логов указаны
от корня репозитория. Тестовые suites пересекаются: результаты нельзя складывать
в число уникальных тестов.

| Команда / проверка | Результат | Лог / доказательство |
| --- | --- | --- |
| `dotnet test Rune/Rune.sln -c Release` | PASS: Syntax 11, Compiler 24, LanguageServer 1; без пропусков | `artifacts/rune-toolchain-final.log`, TRX в `artifacts/rune-headless-final/` |
| `dotnet test IgdrasilProjectTests -c Release --filter …` | PASS: 192/192, без пропусков; полный test project собран без исключения файлов | `artifacts/rune-engine-regression.log`, `artifacts/rune-results/rune-engine-final.trx`; точный filter в `artifacts/rune-engine-filter.txt` |
| Финальный расширенный Windows stdio LSP test | PASS: 1/1; отвечает во время зависшего compiler, затем timeout и recovery | `artifacts/rune-lsp-final-test.log` |
| `dotnet publish Rune/Rune.LanguageServer -c Release --self-contained false -o Rune/Extensions/VSCode/server` | PASS | `artifacts/rune-server-publish-final.log` |
| Linux publish с `-r linux-x64 --self-contained false` | PASS | `artifacts/rune-linux-publish-final.log` |
| Тот же protocol test с Linux server через WSL | PASS: 1/1; fake Windows compiler branch здесь не запускается | `artifacts/rune-linux-lsp-final.log` |
| `node test/grammar.cjs` в VSCode | PASS: реальные Oniguruma/TextMate scopes, включая шесть fixtures | `TEXTMATE_RUNE_SLANG_BOUNDARIES_OK`; `artifacts/rune-textmate-tests.log` |
| `node test/run.cjs` в VSCode | PASS: реальный Extension Host | `artifacts/rune-vscode-final-test.log`, marker `VSCODE_ACTUAL_EXTENSION_HOST_OK` |
| `npm.cmd run package` в VSCode | PASS: VSIX создан | `artifacts/rune-vsix-package.log` |
| `Rune/Extensions/Rider/test-ide.ps1 -RiderHome … -SlangCompilerPath …` | PASS: сборка release ZIP и настоящий editor test | `artifacts/rune-rider-final-test.log`, `artifacts/rune-rider-test/report.txt`, marker `RIDER_ACTUAL_IDE_OK` |

Engine filter включает существующие Forge camera/pass/composition/compute,
GameApplication, profiling, identity, lighting, properties, targets, startup,
WindowTest, PackerTests, precompiled assets и новые Rune tests. Это целевая
регрессия затронутого пути; весь repository test suite без фильтра не запускался.
Существующие compiler warnings старого test project не скрывались.

## Каждый acceptance criterion из задания

Нумерация соответствует стадиям исходного задания. PASS означает проверенный
результат в указанном окружении и описанных границах, а не совместимость со всеми
IDE/Slang версиями.

| Критерий | Статус | Проверка |
| --- | --- | --- |
| 1. `.rune` получает Rune highlighting | PASS | TextMate scopes, VS Code association, настоящий Rider editor |
| 1. Вложенный код получает Slang highlighting | PASS | Upstream Slang grammar, embedded region и Slang type scopes в TextMate/Rider |
| 1. Comments и strings различаются | PASS | Grammar и lexer tests: comments, quoted URL, строки с `//` |
| 1. После shader block восстанавливается Rune | PASS | Тест scopes после closing triple quote |
| 1. Существующие examples подсвечиваются | PASS | Шесть forward/Lit/SSR/SSCS/unlit/compute fixtures |
| 3. Invalid shaders возвращают полезные diagnostics | PASS | Семь malformed Slang cases, реальные compiler messages |
| 3. Invalid compilation не подвешивает LSP | PASS | Сервер отвечает на completion при hanging fixture; compiler deadline |
| 3. После failed compilation работает valid compilation | PASS | Backend tests и real LSP edit/recovery |
| 3. Cancellation и timeout протестированы | PASS | Controlled fixture: оба output pipes, child process, cancellation/deadline, cleanup |
| 3. Существующие valid shaders компилируются | PASS | Реальные Slang tests forward/Lit/SSR/SSCS/compute, engine regression |
| 4. Undefined Fragment identifier имеет правильный Rune range | PASS | Реальный slangc, URI/line/token range, UTF-16 conversion |
| 4. Missing semicolon указывает исходное место | PASS | Source mapping test с реальным compiler |
| 4. Generated declarations не сдвигают user diagnostic | PASS | Properties/preamble и исходный `#line` |
| 4. Несколько stages/passes корректно отображаются | PASS | Exact pass/stage selection и multi-pass mapping tests |
| 4. Generated errors отличимы от authored errors | PASS | `IsGenerated`, related Rune location, synthetic fullscreen stage test |
| 5. Server запускается самостоятельно | PASS | Отдельный stdio process Windows и Linux без graphics initialization |
| 5. Invalid Rune syntax даёт diagnostics | PASS | Lexer/parser recovery и LSP invalid Rune edit |
| 5. Embedded Slang errors отображаются в Rune | PASS | Backend, настоящий LSP, VS Code и Rider diagnostics |
| 5. Editing обновляет diagnostics | PASS | Unsaved full/incremental didChange; версионные snapshots |
| 5. Исправление удаляет diagnostic | PASS | Protocol test и реальный VS Code recovery |
| 5. Rapid typing не создаёт неограниченные compile requests | PASS | Debounce, cancellation, serial backend, rapid versions 5–21, valid-stage reuse test |
| 5. Close освобождает analysis state | PASS | didClose cancellation/state removal и пустая публикация |
| 6. Completion соответствует текущему block | PASS | Enum DepthCompare, Properties/Pass context; actual IDE completion |
| 6. Resource completion включает declared resources | PASS | Shared editor features tests |
| 6. Built-ins имеют корректные types/descriptions | PASS | Actual lowerer-derived pass/stage prefix, matrix hover; compute-only helpers не предлагаются fragment |
| 6. Document symbols дают shader hierarchy | PASS | Shader/Properties/Targets/Passes/stages; protocol и реальные IDE |
| 7. Invalid resource references обнаруживаются | PASS | Реальный `ForgeRenderPipelinePlan` и fixtures |
| 7. Duplicate declarations обнаруживаются | PASS | Properties, targets, passes/stages; structured diagnostics |
| 7. Явно invalid rendering contracts дают diagnostics | PASS | Те же CPU validators/layout/bindings, что использует runtime |
| 7. Legal advanced configurations поддержаны | PASS | SSR/SSCS/compute fixtures, fullscreen depth-write test и engine regression |
| 7. External declarations не считаются invalid local references | PASS | Informational runtime-binding diagnostic вместо ложной local error |

## Остальные стадии и Test A–K

| Требование | Статус | Результат |
| --- | --- | --- |
| Stage 0: audit и reusable infrastructure | PASS | [Архитектура](../architecture/): runtime parser/lowerer/models переиспользованы; независимого несовместимого parser нет |
| Stage 2: structured diagnostics и recovery | PASS | Code/severity/message/document/half-open UTF-16 range/related; partial analysis поверх строгого runtime parser |
| Stage 8: installable VS Code integration | PASS | VSIX, shared server, configuration, local debugging, actual Extension Host |
| Stage 9: Rider syntax + full LSP integration | PASS | ZIP, SDK 262 APIs, actual IDE association/scopes/diagnostics/completion/hover/symbols |
| Stage 10 / Test A: representative valid documents | PASS | Forward, Lit, SSR, SSCS, multi-pass, fullscreen, compute |
| Test B: invalid Rune syntax/recovery | PASS | Syntax tests и real stdio edits |
| Test C: invalid Slang syntax/no hang | PASS | Семь случаев реального compiler и controlled hang fixture |
| Test D: precise source mapping | PASS | Multiple passes/stages, semicolon, generated code, emoji UTF-16 |
| Test E: generated declarations | PASS | Material properties/textures, camera/lighting, sampled inputs, existing built-in compilation tests |
| Test F: local/external/invalid resources | PASS | Shared runtime contract validation и external info |
| Test G: incremental editing | PASS | Valid → invalid → valid, unsaved snapshots |
| Test H: cancellation/obsolete results | PASS | Rapid versions, old-version rejection; replaced snapshots cancelled |
| Test I: failed/timed-out compiler recovery | PASS | Process and backend tests; actual LSP timeout then successful compile |
| Test J: LSP protocol | PASS | Initialize, notifications, multiple docs, save/change/close, shutdown/exit on Windows/Linux |
| Test K: actual IDE integration | PASS | Установленные VS Code и Rider, не mock clients |
| Документация и installable artifacts | PASS | Architecture/install/config/diagnostics/development/validation и пакеты ниже |

## Артефакты и границы проверки

- [VS Code VSIX](../../../artifacts/rune/igdrasil-rune-0.1.0.vsix).
- [Rider plugin ZIP](../../../artifacts/rune/rune-rider-0.1.0.zip), target 262.*.
- [TextMate fallback bundle](../../../artifacts/rune/rune-textmate-0.1.0.zip).
- Linux framework-dependent server: `artifacts/rune/language-server-linux-x64/`.

Пакеты содержат общий framework-dependent server: требуется .NET Runtime 8.
Для глубоких compiler diagnostics нужен slangc; syntax/CPU contracts доступны
без него. Инструкции: [установка](../installation/).

| Дополнительная проверка / будущая возможность | Статус | Причина |
| --- | --- | --- |
| Повторение исходного зависания на точном исходном shader/toolchain | NOT EXECUTED | Точный исходный reproducer не предоставлен. Семь malformed случаев проверены без зависания; первопричина исходного сообщения не установлена. Safety timeout/cancellation проверены отдельно |
| Полный repository test suite без фильтра | NOT EXECUTED | Запущена целевая регрессия 192 tests и отдельный headless toolchain |
| Новая сборка native Bifrost Windows/Linux | NOT EXECUTED | Native implementation не менялась в этой задаче; language analysis не использует native device |
| Self-contained language server packages | NOT EXECUTED | Опубликованы и проверены framework-dependent Windows/Linux; self-contained команды приведены в development guide |
| Другие Rider builds и другие ОС desktop IDE | NOT EXECUTED | Проверены конкретные Windows IDE versions; Linux проверен на уровне сервера |
| P2 formatting/rename/references/semantic tokens/full Slang completion | NOT EXECUTED | За пределами P0/P1; Rune built-in completion реализован |

Исходное зависание не объявляется исправленным по установленной первопричине:
внешний compiler теперь ограничен deadline и корректно отменяется независимо
от того, какой конкретно malformed source вызывает долгую работу. Descriptor
collisions дают условное предупреждение; фактическая liveness и external runtime
resources требуют контекста компилятора/движка. Подробнее: [ограничения](../diagnostics/).
