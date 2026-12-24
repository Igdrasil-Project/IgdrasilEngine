---
title: Проверки Rune tooling и критерии приёмки
order: 5
category: Validation
tags: [rune, tests, vscode, rider, linux, acceptance]
---

## Версия 0.7.1: Enum label = value

Проверено 2026-12-12. Explicit Enum entries используют `"Low" = 16`.
Внутренняя последовательность label/value arguments, EnumOptions, SetEnum,
serialized metadata и GPU layout сохранены. Старые comma pairs читаются для
совместимости; ToEditable/ToString выводят assignment syntax. Auto-index и
numeric-only Enum остаются прежними. Изменения подготовлены при помощи AI.

| Проверка | Статус | Результат / лог в artifacts/ |
| --- | --- | --- |
| Точный пример Low=16, Medium=64, High=128, Ultra=256 / Steps=64 | PASS | Canonical output, resolve/set, editable round-trip, source column RHS |
| Ошибочный lhs/rhs, пустой rhs, repeated '=', не-Enum attribute | PASS | Negative syntax cases |
| Legacy source / binary metadata | PASS | Старый source canonicalizes to '='; raw/compiled bundle regressions |
| Completion / signature help | PASS | Numeric RHS templates, '=' after label, assigned signature; автоматические/numeric формы сохранены |
| Rune solution | PASS | Exit 0; 164/164 (Syntax 104, Compiler 24, LSP 36), 0 skipped; rune-enum-assignment-tests.log |
| Runtime/packer/GPU selection | PASS | Exit 0; 77/77, 0 skipped; rune-enum-assignment-runtime.log |
| Настоящий VS Code | PASS | Exit 0; assigned signature assertion и existing editor checks; rune-enum-assignment-vscode.log |
| Настоящий Rider | PASS | Exit 0; assigned signature assertion и existing editor checks; rune-enum-assignment-rider.log |
| TextMate grammar | PASS | Exit 0; существующий assignment scope поддерживает '=' |
| VSIX / Rider/TextMate packaging | PASS | 0.7.1; rune-enum-assignment-vsix-package.log, rider.log |
| Windows/Linux self-contained server builds | PASS | Exit 0; rune-enum-assignment-server-win.log, server-linux.log |
| Package DLL integrity | PASS | Совпали server, syntax, semantics, BifrostWrapper; rune-enum-assignment-package-verification.log |
| Linux runtime повтор этой версии | NOT EXECUTED | Сборки выполнены; запуск через ранее не отвечающий WSL не заявляется |

Команды прежние, с финальными manifests 0.7.1:

~~~powershell
dotnet test Rune/Rune.sln -c Release --no-restore -m:1
dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore --filter 'FullyQualifiedName~RunePropertyAttributeTests|FullyQualifiedName~ForgePropertiesTests|FullyQualifiedName~PackerTests|FullyQualifiedName~ForgePropertiesIntegrationTests'
dotnet run --project Rune/Tools/Rune.CLI -c Release --no-restore -- generate-grammar Rune/Extensions/Shared
dotnet publish Rune/Rune.LanguageServer -c Release --no-restore --self-contained false -o Rune/Extensions/VSCode/server
# Extensions/VSCode: npm.cmd run prepare-shared; node test/grammar.cjs; node test/run.cjs; npm.cmd run package
Rune/Extensions/Rider/test-ide.ps1 -RiderHome D:/JetBrains/Rider -SlangCompilerPath $env:IGDRASIL_TEST_SLANGC -TimeoutSeconds 160
dotnet publish Rune/Rune.LanguageServer -c Release -r win-x64 --self-contained true -o artifacts/rune/language-server-win-x64
dotnet publish Rune/Rune.LanguageServer -c Release -r linux-x64 --self-contained true -o artifacts/rune/language-server-linux-x64
~~~

Tests использовали те же pinned Slang/clang-format paths и env, что описаны в
0.7.0 ниже. Existing compiler/deprecated SDK и VS Code host warnings не подавлялись.
Сумма selections не является числом уникальных tests; полный repository-wide suite
не запускался. [Точный синтаксис и migration](../attributes/).
## Версия 0.7.0: текстовые Enum и SetEnum

Проверено 2026-12-12. Реестр и validator общие для Rune parser/compiler, Forge
parameters и обоих IDE. Generic attribute grammar не изменялась. Код и документация
обновлены при помощи AI; production shaders и Git history/diffs не затрагивались.

| Критерий | Статус | Свидетельство |
| --- | --- | --- |
| Automatic label indices 0..N-1 | PASS | Int/UInt; editable и raw binary bundle round-trip |
| Explicit label/value pairs | PASS | Sparse и negative Int, UInt max 4294967295, Int min -2147483648 |
| Numeric Enum backward compatibility | PASS | Float numeric membership и существующие scalar validation tests |
| SetEnum по property/label | PASS | ForgeParameters и material/compute facade; typed setters остаются доступны |
| Validation | PASS | Duplicate labels/IDs, пустые labels, mixed forms, incomplete pairs, booleans, fractional/overflow IDs, incompatible property types, invalid defaults и constraints |
| Atomic rejection | PASS | Unknown/case-mismatched labels сохраняют прежние bytes; unknown property rejected |
| Metadata | PASS | Immutable EnumOptions(Label,Value), прежний EnumValues, ResolveEnum; source literal arguments сохранены |
| Compilation / serialization | PASS | Compiled bundle explicit IDs и raw bundle automatic IDs; restored parameters.SetEnum |
| Graphics / compute / precompiled pipeline | PASS | Новый реальный GPU scenario с Int/UInt textual enums; pixel readback и existing parameter snapshots |
| VS Code hints | PASS | Настоящий extension host: default numeric value 4 с detail Transparent, три Enum signatures |
| Rider hints | PASS | Настоящий IDE: те же value/detail и signatures через общий server |
| Shared grammar | PASS | Регенерация и TextMate boundary tests exit 0; strings/numbers используют существующие scopes |
| Package integrity | PASS | Актуальные server, Syntax, Semantics и BifrostWrapper hashes совпали в VSIX и Rider ZIP |
| Windows/Linux server builds | PASS | Self-contained publish exit 0 для обоих RID |
| Linux runtime | NOT EXECUTED | WSL /bin/true не ответил за 5 s; остановлен только свой frontend, без глобального restart |

Фактические результаты (exit 0):

| Запуск | Результат | Лог в artifacts/ |
| --- | --- | --- |
| Rune/Rune.sln Release -m:1 | 155/155: Syntax 95, Compiler 24, LanguageServer 36; 0 skipped | rune-enum-tests.log |
| Обычный IgdrasilProjectTests, selected metadata/packer/GPU | 68/68, 0 skipped; все исходники проекта компилируются | rune-enum-runtime.log |
| VS Code editor и VSIX packaging | Все assertions; package 0.7.0 | rune-enum-vscode.log, rune-enum-vsix-package.log |
| Rider editor и packaging | Все assertions; plugin/TextMate 0.7.0 | rune-enum-rider.log |
| Bundled server publish | PASS | rune-enum-publish.log |
| win-x64 / linux-x64 publish | PASS | rune-enum-server-win.log, rune-enum-server-linux.log |
| Assembly SHA verification | PASS | rune-enum-package-verification.log |

Вызовы:

~~~powershell
$env:IGDRASIL_TEST_SLANGC = (Resolve-Path 'artifacts/rune-auto-cache-win/slang-2026.23-win-x64-9fce5e31cc45/bin/slangc.exe').Path
$env:RUNE_TEST_CLANG_FORMAT = (Resolve-Path 'artifacts/rune-auto-cache-win/clang-format-21.1.7-win-x64-58ec6d955f1e/clang_format/data/bin/clang-format.exe').Path
dotnet test Rune/Rune.sln -c Release --no-restore -m:1
dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore --filter 'FullyQualifiedName~RunePropertyAttributeTests|FullyQualifiedName~ForgePropertiesTests|FullyQualifiedName~PackerTests|FullyQualifiedName~ForgePropertiesIntegrationTests'
dotnet run --project Rune/Tools/Rune.CLI -c Release --no-restore -- generate-grammar Rune/Extensions/Shared
dotnet publish Rune/Rune.LanguageServer -c Release --no-restore --self-contained false -o Rune/Extensions/VSCode/server
$env:RUNE_TEST_SLANGC = $env:IGDRASIL_TEST_SLANGC
Push-Location Rune/Extensions/VSCode
npm.cmd run prepare-shared
node test/grammar.cjs
node test/run.cjs
npm.cmd run package
Pop-Location
Rune/Extensions/Rider/test-ide.ps1 -RiderHome D:/JetBrains/Rider -SlangCompilerPath $env:IGDRASIL_TEST_SLANGC -TimeoutSeconds 160
dotnet publish Rune/Rune.LanguageServer -c Release -r win-x64 --self-contained true -o artifacts/rune/language-server-win-x64
dotnet publish Rune/Rune.LanguageServer -c Release -r linux-x64 --self-contained true -o artifacts/rune/language-server-linux-x64
~~~

Остались existing compiler/deprecated SDK notices и посторонние VS Code host MCP
warnings. Это не skips/failures Rune. Полный repository-wide suite — NOT EXECUTED.
155 и 68 — разные selections с частично linked canonical tests; они не суммируются
как уникальные cases. Native Bifrost ABI/layout не менялись: labels разрешаются на CPU.

| Package | SHA256 |
| --- | --- |
| igdrasil-rune-0.7.0.vsix | D2D58526E535796BB5FE20DBF59A92935144D70DA313503CB1E618A7A1A64D1B |
| rune-rider-0.7.0.zip | AC1D7511665505FCF0A8E98A315DA2DB41CF924CC4E4745BDE7F590F8E614D8E |

[Синтаксис, API, стабильность ID и ограничения hints](../attributes/).
## Версия 0.6.0: Property Attributes

Проверено 2026-12-12 на финальных исходниках. Current working tree принят как
источник истины; Git history/diffs и production Lit/SSR/SSCS shaders не менялись.
Старый четырёхаргументный constructor ShaderPropertyDefinition сохранён.

| Критерий | Статус | Проверка |
| --- | --- | --- |
| Generic attributes без arguments / positional literals / несколько attributes | PASS | Общий Rune parser; numbers, JSON strings и boolean literals различаются до semantic validation |
| Совместимость старых Properties | PASS | Existing syntax/compiler/render regressions; старый constructor ABI сохранён |
| Общие категории и registry | PASS | Constraint, Policy, Presentation, Resource, Documentation; 22 initial descriptors |
| Range / Min / Max / NonZero / Finite / Enum / PowerOfTwo | PASS | Metadata validation, invalid defaults, conflicts и typed setters |
| Явный Clamp | PASS | Range correction; Enum/PowerOfTwo/NonZero не обходятся |
| DisplayName / Tooltip / Group / Color / HDR / Step / Logarithmic / Hidden / ReadOnly / Unit | PASS | Shared immutable metadata, type compatibility и editor hints без shader transformations |
| SRGB / Linear / NormalMap / NoMipmaps | PASS | Static conflicts, actual resource format и mip-count contract; incompatible live texture assignment rejected |
| Unknown / duplicate / bad count/type / invalid logarithmic bounds | PASS | Canonical negative cases и source diagnostics |
| Runtime setters и атомарность | PASS | Numeric vector целиком проверяется до записи; failed texture assignment сохраняет retained handle/version |
| Instance/default/deserialized validation | PASS | ForgeParameterLayout/default initialization; restored compiled shader schema повторно проверяется до material creation/upload |
| Неизменяемый metadata API | PASS | Read-only attribute/argument/Enum collections, computed constraints и presentation/resource queries |
| Parse / compilation / cache model / serialization preservation | PASS | Editable round-trip, recording compiler requests, real binary asset bundles, raw/compiled definitions; existing cache/lowering path сохранён |
| Shader instructions / bindings / layout | PASS | Metadata не эмитится в shader code; те же uniform slots/texture slots, ByteSize, existing graphics/compute snapshots regression |
| Векторы | PASS | Component-wise numeric constraints; atomic rejection подтверждён byte snapshot |
| LSP attributes | PASS | Names/arguments completion, associated property type filtering, signatures, hover, precise attribute/argument spans |
| Общая TextMate grammar | PASS | [Name] scopes и существующие Rune/Slang boundaries; grammar tests exit 0 |
| Production shader preservation | PASS | Менялись только tooling/test examples; численные Lit/SSR/SSCS implementations не затрагивались |

[Синтаксис и публичный API атрибутов](../attributes/).
Матрицы и тесты не заявляют Double uniform support: Double metadata существует,
но Forge backend по-прежнему явно отклоняет этот uniform type. Numeric matrix
constraints не введены. NoMipmaps использует реальный текущий Forge contract:
все публично создаваемые sampled images/views single-mip.

## Версия 0.6.0: Full Embedded Slang IntelliSense

Используются реальные slangc/slangd из одного pinned Slang 2026.23 package.
`slangc -version` фактически вернул 2026.23; initialize slangd — serverInfo 1.8.
Это разные версии compiler release и language-server implementation. Capabilities:
artifacts/rune-slangd-capabilities.json. Версия compiler:
artifacts/rune-attributes-compiler-version.log.

| Критерий / acceptance case | Статус | Проверка |
| --- | --- | --- |
| Official language server, без independent Slang analyzer | PASS | Реальный slangd stdio; existing compiler-definition identity adapter для local references/rename |
| Actual Rune lowering / generated properties, textures, bindings, built-ins | PASS | SlangProjection использует RuneSemanticToSlangLowerer, UseForgeParameters и current pass/stage |
| Context/local completion | PASS | Native items с data/resolve, localValue в scope |
| SurfaceData / structure members | PASS | Native normal/roughness completion и SurfaceData type hover |
| RuneLightData / RuneLights | PASS | Native engine struct/buffer и color member |
| Material texture methods | PASS | Native Albedo.Sample completion |
| Intrinsics | PASS | Native sin completion, не keyword substitution |
| User functions / parameters / overloads | PASS | Native evaluate signatures (>=2), amount parameter, helper resolution |
| Hover documentation | PASS | Authored /// Evaluate a surface response из slangd, actual type information |
| Imported modules | PASS | Local .slang file: completion, external definition; external rename не выдаёт edits |
| Stage-specific Rune built-ins | PASS | Compute RuneOutput/RuneStore; RuneOutput отсутствует в fragment translation unit |
| Go to definition / references / rename | PASS | Existing locals/functions, shadowing и overload identity regression; разные stages независимы |
| Semantic diagnostics до runtime compilation | PASS | slangDiagnostics=false: undefined identifier, incompatible struct-to-float и syntax error приходят из slangd |
| Semantic highlighting | PASS | Native legend translation, generated spans excluded, UTF-16 ranges, non-overlapping data; actual VS Code/Rider requests |
| Unsaved document edits / versions | PASS | Stable virtual URI, explicit incremental replacement range, increasing native version |
| Незакрытый/ошибочный source, включая EOF | PASS | Real member completion в незакрытом stage, не offline keyword fallback |
| Bidirectional mappings | PASS | Native diagnostics/definitions/tokens mapped; Rune-envelope newline edit с тем же absolute stage offset даёт новую правильную строку |
| Completion edits / stale resolve protection | PASS | Mapped native responses; old sourceHash rejects completion resolve; generated-range edits filtered |
| Generated declarations protected | PASS | Native generated/external targets не записываются mapped rename; authored property changes проходят Rune index |
| Cancellation и obsolete snapshots | PASS | Existing cancel/recovery и ordered shutdown cases, versioned workspace edits |
| Diagnostic dedup / clear after correction | PASS | Ошибка остаётся после unrelated edit и исчезает после исправления; fast и native publications проверены |
| Shared VS Code / Rider implementation | PASS | Оба actual editor tests с тем же server/semantics assemblies |
| Headless | PASS | LSP/standalone tests не создают context/window; native Bifrost.dll отсутствует в IDE server bundles |

Ограничения проверены и документированы: native slangd не объявляет references/rename
providers; stage-local adapter использует его definition identities. Workspace-wide
Slang rename, preprocessing-aware edits, prototype linking и external/generated
writes не заявляются. Imported modules проверены на local/shared filesystem;
unsaved overlays внешних modules отсутствуют. Auto-import edits в generated preamble
не применяются. Geometry-specific Rune runtime lowering отдельно не проверялся;
проверены Vertex/Fragment/Compute. Theme colors и другие версии slangd — NOT EXECUTED.

## Версия 0.6.0: фактические сборки и проверки

| Запуск | Exit code | Результат / лог в artifacts/ |
| --- | --- | --- |
| Rune solution build/test, Release, без source exclusions | 0 | 138/138: Syntax 78, Compiler 24, LanguageServer 36; 0 skipped; rune-attributes-intellisense-final.log |
| Обычный IgdrasilProjectTests build + metadata/packer/GPU selection | 0 | 50/50, 0 skipped; rune-attributes-runtime-final.log |
| Real resource validation / existing graphics+compute properties | 0 | В составе предыдущих 50, два GPU cases; также rune-attributes-gpu.log |
| Official Slang context + documentation | 0 | rune-slangd-context-completion.log |
| Unclosed stage/EOF completion | 0 | 2/2; rune-slangd-incomplete.log |
| Native diagnostic persistence/clear | 0 | rune-slangd-diagnostic-persistence.log |
| Envelope-only mapping refresh | 0 | rune-slangd-envelope-mapping.log |
| VS Code actual editor | 0 | ATTRIBUTE_CONTRACT, SLANG_SEMANTIC_TOKENS и existing editor checks; rune-attributes-vscode-final.log |
| Rider actual editor | 0 | Type-aware attributes/signatures, native semantic data и existing operations; rune-attributes-rider-final.log |
| Shared TextMate grammar | 0 | TEXTMATE_RUNE_SLANG_BOUNDARIES_OK |
| Framework-dependent bundled server publish | 0 | rune-attributes-publish.log |
| Self-contained Windows x64 publish + full native IntelliSense test | 0 | rune-attributes-server-win.log, rune-attributes-standalone-win.log (1/1) |
| Self-contained Linux x64 publish | 0 | rune-attributes-server-linux.log |
| Linux runtime | NOT EXECUTED | WSL Debian probe /bin/true не ответил за 5 s; остановлен только свой frontend, WSL не перезапускался |
| VSIX / Rider / TextMate packaging | 0 | 0.6.0 artifacts; rune-attributes-vsix-package.log, rider-final.log |
| Package assembly integrity | 0 | Rune.LanguageServer, Syntax, Semantics, BifrostWrapper SHA совпадают в обоих пакетах; rune-attributes-package-verification.log |

Final tests прошли без source-file exclusions и без Ignore/skip для новых cases.
Полный repository-wide suite — NOT EXECUTED: запускались указанные целевые наборы.
138 и 50 — разные test selections с частично linked canonical tests; это не
заявление о 188 уникальных тестах. MSBuild сохраняет existing compiler warnings;
Rider сообщает deprecated SDK API notice. VS Code host пишет свои MCP marketplace
warnings; Rune assertions и exit codes успешны, overlapping-token warnings в
финальном логе отсутствуют. Первые диагностические прогоны выявили URI normalization,
configuration refresh, range-less didChange и native dedup issues; финальные
регрессии покрывают исправления, ранние red logs не выдаются за pass.

Команды, выполненные из корня репозитория:

~~~powershell
$env:IGDRASIL_TEST_SLANGC = (Resolve-Path 'artifacts/rune-auto-cache-win/slang-2026.23-win-x64-9fce5e31cc45/bin/slangc.exe').Path
$env:RUNE_TEST_CLANG_FORMAT = (Resolve-Path 'artifacts/rune-auto-cache-win/clang-format-21.1.7-win-x64-58ec6d955f1e/clang_format/data/bin/clang-format.exe').Path
dotnet test Rune/Rune.sln -c Release --no-restore -m:1
dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore --filter 'FullyQualifiedName~RunePropertyAttributeTests|FullyQualifiedName~ForgePropertiesTests|FullyQualifiedName~PackerTests|FullyQualifiedName~ForgePropertiesIntegrationTests'
dotnet run --project Rune/Tools/Rune.CLI -c Release --no-restore -- generate-grammar Rune/Extensions/Shared
dotnet publish Rune/Rune.LanguageServer -c Release --no-restore --self-contained false -o Rune/Extensions/VSCode/server
$env:RUNE_TEST_SLANGC = $env:IGDRASIL_TEST_SLANGC
Push-Location Rune/Extensions/VSCode
npm.cmd run prepare-shared
node test/grammar.cjs
node test/run.cjs
npm.cmd run package
Pop-Location
Rune/Extensions/Rider/test-ide.ps1 -RiderHome D:/JetBrains/Rider -SlangCompilerPath $env:IGDRASIL_TEST_SLANGC -TimeoutSeconds 160
dotnet publish Rune/Rune.LanguageServer -c Release -r win-x64 --self-contained true -o artifacts/rune/language-server-win-x64
dotnet publish Rune/Rune.LanguageServer -c Release -r linux-x64 --self-contained true -o artifacts/rune/language-server-linux-x64
~~~

Standalone Windows проверялся FullIntelliSenseUsesRealStructLightsTexturesLocalsIntrinsicsAndOverloads
при RUNE_TEST_SERVER_COMMAND, указывающем на published Rune.LanguageServer.exe.

| Артефакт в artifacts/rune | SHA256 |
| --- | --- |
| igdrasil-rune-0.6.0.vsix | 65F049278CA91D90C0FF0B0D123F1F9783E96C30D6FE1E36363CAED87C942C24 |
| rune-rider-0.6.0.zip | 9C010F5FE6623FA2F5CB735D76D2DC5F1DBBE71929122356B262F3C0176C21C0 |
| rune-textmate-0.6.0.zip | F00D1963C1A431F64738DD3E17C604C722F7E10D07427E79B409C639DD802E11 |

[Property Attributes](../attributes/) · [Embedded Slang contracts и ограничения](../slang/).
Код и документация обновлены при помощи AI.
## Версия 0.5.0: generalized attachment contracts

Проверено 2026-12-12. Плагины используют один Rune server с актуальным BifrostWrapper.
Новые canonical tests находятся в IgdrasilProjectTests/Tests/Unit/RuneAttachmentToolingTests.cs
и связаны с Rune.Syntax.Tests, без отдельной копии реализации.

| Критерий | Статус | Свидетельство |
| --- | --- | --- |
| ColorNames / InputTexture / Optional / Sampler / ColorAttachment / UInt | PASS | Общая vocabulary, hover и сгенерированная grammar обеих IDE |
| Completion аргументов незавершённых деклараций | PASS | Texture properties, targets, target-local names/indices, Bool flags, enums load/store/filter/address; 10 новых cases |
| Definition / references / scoped rename | PASS | ColorNames ↔ InputTexture; одинаковое имя другого target не меняется; property/flag/target references также учитываются |
| Runtime contract diagnostics | PASS | Используются shared parser и ForgeRenderPipelinePlan; missing required attachment, неверный property/flag type, duplicate names |
| Rune suite | PASS | 50 syntax/navigation + 24 compiler + 24 LSP = 98/98, 0 skipped; exit 0; artifacts/rune-contract-tests-final.log |
| VS Code actual editor | PASS | Применён scoped rename, completion/hover/definition/references, existing embedded Slang regression; exit 0; artifacts/rune-contract-vscode.log |
| Rider actual editor | PASS | Настоящий editor и общий server; applied scoped rename, новые и existing Slang операции; exit 0; artifacts/rune-contract-rider.log |
| TextMate scopes | PASS | resource/property/attachment captures, new keywords и enum values; node test/grammar.cjs exit 0 |
| Bundled server и contracts | PASS | SHA256 Rune.LanguageServer, Rune.Syntax, Rune.Semantics, BifrostWrapper совпадают в VSIX и Rider ZIP; artifacts/rune-contract-package-verification.log |
| Self-contained Windows x64 | PASS | Publish exit 0; реальный stdio LSP test 1/1 exit 0; artifacts/rune-contract-server-win.log и rune-contract-standalone-win-test.log |
| Self-contained Linux x64 build | PASS | Publish exit 0; artifacts/rune-contract-server-linux.log |
| Linux runtime повтор этой версии | BLOCKED | WSL Debian не отвечает даже на /bin/true; task-owned probe остановлен через 5 s; глобальный WSL не перезапускался |
| Installable packages | PASS | VSIX, Rider ZIP и TextMate ZIP 0.5.0; packaging exit 0 |

Первый параллельный suite запуск попал в существующий односекундный timeout
process fixture; повтор -m:1 прошёл полностью, timeout теста не менялся.
Лог первой попытки сохранён в artifacts/rune-contract-tests.log.
VS Code пишет дополнительные MCP marketplace warnings своего host, они не
относятся к Rune; все Rune assertions и extension host exit code успешны.
Rider test-only Java fixture имеет existing deprecated API compilation notice.

Команды из корня репозитория (Windows PowerShell):

~~~powershell
$env:IGDRASIL_TEST_SLANGC = (Resolve-Path 'artifacts/rune-auto-cache-win/slang-2026.23-win-x64-9fce5e31cc45/bin/slangc.exe').Path
$env:RUNE_TEST_CLANG_FORMAT = (Resolve-Path 'artifacts/rune-auto-cache-win/clang-format-21.1.7-win-x64-58ec6d955f1e/clang_format/data/bin/clang-format.exe').Path
dotnet test Rune/Rune.sln -c Release --no-restore -m:1
dotnet run --project Rune/Tools/Rune.CLI -c Release --no-restore -- generate-grammar Rune/Extensions/Shared
dotnet publish Rune/Rune.LanguageServer -c Release --self-contained false -o Rune/Extensions/VSCode/server
$env:RUNE_TEST_SLANGC = $env:IGDRASIL_TEST_SLANGC
Push-Location Rune/Extensions/VSCode
npm.cmd run prepare-shared
node test/grammar.cjs
node test/run.cjs
npm.cmd run package
Pop-Location
Rune/Extensions/Rider/test-ide.ps1 -RiderHome D:/JetBrains/Rider -SlangCompilerPath $env:IGDRASIL_TEST_SLANGC -TimeoutSeconds 160
Rune/Extensions/Rider/build.ps1 -RiderHome D:/JetBrains/Rider
dotnet publish Rune/Rune.LanguageServer -c Release -r win-x64 --self-contained true -o artifacts/rune/language-server-win-x64
dotnet publish Rune/Rune.LanguageServer -c Release -r linux-x64 --self-contained true -o artifacts/rune/language-server-linux-x64
~~~

Self-contained Windows проверялся canonical RealStdioServerSupportsUnsavedEditsMappedErrorsFeaturesAndOrderedShutdown
с RUNE_TEST_SERVER_COMMAND, указывающим на опубликованный Rune.LanguageServer.exe.

SHA256 installable packages:

| Артефакт в artifacts/rune | SHA256 |
| --- | --- |
| igdrasil-rune-0.5.0.vsix | 88BC84C13FD52ED8E421B39B3587F4CBAADB326AED7E9CD281A5DF67D6236231 |
| rune-rider-0.5.0.zip | A9D7F0EB194AEB184B04442D70EEA93C312C3232AD470EC66B896FC3494097B3 |
| rune-textmate-0.5.0.zip | 3EB0F8C4CFF6190AC5B84DE505578AFF34ADE0CCB0341EBCDF60C3953DEB65C9 |

[Новые контракты и точный Rune/C# API](../../../BifrostWrapper/Docs/forge/attachments/).
Код и документация обновлены при помощи AI.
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

## Scroll 0.8.0

[Формат, AssetManager, builder, LSP, IDE и матрица A–V](../scroll/validation/).

