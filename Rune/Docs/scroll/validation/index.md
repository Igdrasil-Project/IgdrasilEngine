---
title: Scroll 0.8.0 — выполненные проверки
order: 2
category: Validation
tags: [scroll, tests, packaging, vscode, rider, vulkan]
---

## Результаты 13 декабря 2026

Проверки выполнялись на текущем Windows дереве. PASS ниже означает выполненный
тест или запущенный пример, а не только успешную компиляцию.

| Критерий задания | Статус | Проверка |
|---|---|---|
| A Basic parsing | PASS | Scalar/sequence/texture document model, точные line/column. |
| B Rune defaults | PASS | Пропущенные overrides получают typed defaults и provenance. |
| C Typed decoding | PASS | Bool/Int/UInt/Float/Double/String, vectors, matrices и texture refs; Forge subset явно ограничен. |
| D Vector representations | PASS | Tuple и sequence совпадают для всех vectors/matrices, лишние/недостающие компоненты отклоняются. |
| E Enum | PASS | Numeric/automatic/explicit IDs; quoted numeric labels; round trip. |
| F Invalid properties | PASS | Неизвестные имена с контекстом, dimensionality/type/range/Enum diagnostics. |
| G Inheritance | PASS | Три уровня, приоритеты, source provenance, local overrides при записи. |
| H Cycles | PASS | Self/circular chain без зависания; запрет изменения shader/type. |
| I Textures | PASS | Defaults и настоящий PNG ImageAsset, metadata validation; unsupported integer images явно отклоняются. |
| J Independence | PASS | Два реальных GPU экземпляра одного packaged Scroll дают разные ожидаемые pixels; definition не меняется. |
| K Program reuse | PASS | Packaged SPIR-V, заведомо отсутствующий runtime slangc; создание нескольких экземпляров и изменение значений без compilation. Native GPU object sharing не заявляется. |
| L Discovery | PASS | Настоящий ProjectAssetPackager автоматически импортирует .scroll; отдельная регистрация файлов не нужна. |
| M Build validation | PASS | Отсутствующие parent/texture/shader, enum/property ошибки, циклы, type mismatch и duplicate canonical IDs останавливают запись bundles. |
| N Dependencies | PASS | Parent/Rune/image в настоящих отдельных bundles, registry entries и transitive dependencies. |
| O Packaged runtime | PASS | Исходная папка удалена перед загрузкой; LoadScrollAsync получает Child → Parent → Program → Pixel через существующий IAssetManager из package outputs. Отдельно выполнен precompiled Vulkan pipeline из bundle. |
| P Serialization | PASS | Deterministic local overrides, labels/quotes/tuples; наследуемые значения не разворачиваются. Comments/formatting не lossless. |
| Q LSP completion | PASS | Shader/parent/texture keys из manifest asset root (JSON/YAML/YML), Rune-only parameters, Bool и Enum; stdio и actual IDE. |
| R LSP diagnostics | PASS | Реальный server, source ranges; actual VS Code/Rider editor highlights. |
| S Cross-document | PASS | Несохранённые Rune и parent меняют диагностику открытого child без смены его версии. |
| T IDE integration | PASS | Настоящий VS Code extension host и Rider 262 с изолированным test plugin/profile, а не mock LSP clients. |
| U Legacy compatibility | PASS | Rune solution; обычный central test project без file exclusions; manual Forge properties graphics/compute и GameApplication regressions. Полный production game отдельно не запускался. |
| V Vulkan | PASS | Validation-enabled context, descriptors/retained textures, compute → graphics, ScenePostEffect Previous routing и pixel readback, errors queue пуста. |

Дополнительные границы:

| Проверка | Статус | Причина |
|---|---|---|
| Запуск под Linux | BLOCKED | WSL /bin/true не завершился за 5 секунд. Завершён только собственный probe process; WSL не перезапускался. |
| Self-contained server win-x64 / linux-x64 publish | PASS | Оба publish выполнены с exit 0. Это не означает Linux execution. |
| Опубликованный win-x64 server | PASS | Дополнительно выполнены 6 Scroll protocol/workspace tests с реальным опубликованным EXE. |
| Ручная интерактивная IDE проверка под Linux | NOT EXECUTED | Linux IDE runtime в этой сессии недоступен. |
| Общий engine asset hot reload | NOT EXECUTED | Такой инфраструктуры в текущем дереве нет; future integration points документированы, система не заявляется реализованной. |
| GPU String/Double, integer image codec, native pipeline interning | NOT EXECUTED | Не входят в поддерживаемый текущий Forge/image contract. Парсер типов проверен отдельно. |
| Полная игра, реальные SSR/SSCS solvers | NOT EXECUTED | Production shaders и solvers не менялись; sample shaders диагностические. |

## Команды и журналы

Выполнять из корня репозитория. Пути инструментов передаются окружением;
GPU tests требуют native Bifrost и доступных Vulkan validation layers.

```powershell
$env:IGDRASIL_TEST_SLANGC = 'path/to/slangc.exe'
$env:RUNE_TEST_CLANG_FORMAT = 'path/to/clang-format.exe'
dotnet test Rune/Rune.sln -c Release --no-restore -m:1 --logger 'console;verbosity=normal'
dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore -m:1 `
  --filter 'FullyQualifiedName~Scroll|FullyQualifiedName~RunePropertyAttributeTests|FullyQualifiedName~ForgePropertiesTests|FullyQualifiedName~PackerTests|FullyQualifiedName~ForgePropertiesIntegrationTests|FullyQualifiedName~GameApplicationTests'
dotnet run --project RenderWorkbench/ScrollDemo/ScrollDemo.csproj -c Release
dotnet run --project RenderWorkbench/ScrollDemo/ScrollDemo.csproj -c Release -- --run
```

Rune solution: **214/214** (Syntax 148, Compiler 24, LanguageServer 42).
Central selected runtime/packaging/GameApplication/Scroll suite: **148/148**.
Новых пропусков тестов нет. Команды завершены с exit 0.

```powershell
dotnet publish Rune/Rune.LanguageServer/Rune.LanguageServer.csproj -c Release --self-contained false -o Rune/Extensions/VSCode/server
npm.cmd --prefix Rune/Extensions/VSCode run package
node Rune/Extensions/VSCode/test/grammar.cjs
$env:RUNE_TEST_SLANGC = $env:IGDRASIL_TEST_SLANGC
node Rune/Extensions/VSCode/test/run.cjs
Rune/Extensions/Rider/test-ide.ps1 -RiderHome 'path/to/Rider' -SlangCompilerPath $env:IGDRASIL_TEST_SLANGC -TimeoutSeconds 160
```

Результаты сохраняются в artifacts/:

- scroll-core-build.log, scroll-runtime-build.log — affected library builds.
- scroll-runtime-regression.log — центральный набор, включая actual package tests и GPU.
- scroll-rune-regression.log — полная Rune solution.
- scroll-gpu-tests.log — отдельный Vulkan запуск packaged Scroll.
- scroll-demo-package.log / scroll-demo-gpu.log — исполняемый demonstration.
- scroll-vscode-test.log / scroll-rider-test.log — реальные IDE.
- scroll-grammar-test.log / scroll-vsix-package.log — grammar и VSIX.
- scroll-server-publish.log / scroll-server-win-publish.log / scroll-server-linux-publish.log — server publish.
- scroll-package-verification.log — состав пакетов и совпадение bundled DLL hashes.
- scroll-linux-probe.log — ограниченный Linux probe.

Build/test commands выполняются последовательно при общей output directory:
ранний параллельный build столкнулся с Windows file lock запущенного тестового
language server. После завершения процесса повторный обычный build/test прошёл;
файлы из проекта не исключались и проверки не отключались.

Обычные предупреждения старых math типов, nullable legacy modules, NU1701 WebSocketSharp
и deprecated Rider SDK hooks не подавлялись. В VS Code log также остаются сообщения
постороннего MCP marketplace host; они не являются Scroll diagnostic.

См. [формат и API](../), [архитектурный аудит](../architecture/) и
[общую историю языковых проверок](../../validation/).

Изменения подготовлены при помощи AI.
