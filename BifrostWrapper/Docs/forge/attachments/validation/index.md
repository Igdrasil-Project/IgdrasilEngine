---
title: Render attachments — результаты проверок
order: 1
category: Validation
tags: [forge, rune, attachments, vulkan, tests]
---

Проверено 12 декабря 2026 года. Источник истины — текущее рабочее дерево;
Git history и commit diffs не использовались. Логи находятся в `artifacts`
корня репозитория. PASS означает проверку в указанном объёме.

## Критерии задания

| Критерий | Статус | Реализация / свидетельство |
| --- | --- | --- |
| Аудит существующих возможностей | PASS | Таблица в [руководстве](../); расширены existing MRT, ColorFormats, external targets и scheduler |
| Несколько outputs одним geometry draw | PASS | Test A, реальные GPU, 1×/4× MSAA |
| Независимые форматы / output locations | PASS | Test B: RGBA8, RGBA16Float, R32Uint, exact uint readback |
| Per-attachment clear/load/store | PASS | ColorAttachment / ColorAttachments; float/uint clear, DontCare, discard-read validation |
| Resize и resource lifetime | PASS | Test H; шесть resize с несколькими кадрами в полёте, retained final output |
| Аппаратный лимит attachments | PASS | Проверка maxColorAttachments; managed limit 8, тест превышения |
| Произвольные target-local имена | PASS | ColorNames, проверка дублей/неизвестных имён, UserEnergy/UserHeat |
| Original Scene / accumulated Previous / depth | PASS | Сохранена прежняя маршрутизация; Test D, depth/composition regressions |
| External и effect-local resources | PASS | Named external subsets, local intermediate, compute → fragment |
| Optional inputs / required errors | PASS | Test E; typed zero fallback, Bool property; диагностика имени/типа/missing required |
| Mixed geometry / отсутствие stale data | PASS | Test F в обоих draw orders: ближний single-output затирает дальние custom outputs typed zero с учётом depth |
| Availability и per-pixel validity | PASS | Документировано: флаг относится к ресурсу; missing outputs zero; shader может писать alpha validity |
| Generic Rune interface / API contract | PASS | InputTexture, Properties, ColorNames; точные Rune/Slang declarations в руководстве |
| Sampling, dimensions, integer access | PASS | Tests C/H, exact uint readback, fragment/compute sampling |
| Независимые samplers | PASS | WithSampler без image copy, Rune Sampler, nearest integer; sampler-alias feedback rejected на Windows |
| Опциональный PBR layout | PASS | Документация/Workbench: Color/Normal/Material/Albedo/Depth; custom UserHeat |
| Минимальный forward | PASS | SceneAttachments по умолчанию пуст; single-output regressions, optional-off Workbench |
| Vulkan synchronization / descriptor formats | PASS | Test J, geometry → fragment/compute, sequential effects, resize, 0 validation errors |
| Нет routine device-wide idle | PASS | Переиспользован existing scheduling/lifetime; новый путь не добавляет device-wide idle |
| Нет лишних geometry renders / full-frame copies | PASS | Общий scene target, retained views, ping-pong только color, typed fallback 1×1 |
| Нет per-material scene attachments | PASS | Attachments принадлежат камере; разные geometry pipelines пишут в общий target |
| Diagnostic shaders / Workbench | PASS | Новые AttachmentTestScene.cs и два attachments-*.rune; оба режима реально отрендерены на трёх GPU |
| Обратная совместимость | PASS | Test I и выбранные regressions; unnamed MRT сохраняет прежний clear всех float slots |
| Rune/Forge documentation | PASS | Синтаксис, generated Slang, C# API, lifetime, sample в [руководстве](../) |
| Actual builds / regression tests | PASS | Таблица ниже; test project без исключения файлов |
| Repository guidance / authoritative tree | PASS | Прочитаны .agents; Git history/diffs не использовались |
| Existing infrastructure / отсутствие duplicate backend | PASS | Расширен existing forward/MRT путь, без обязательного G-buffer |
| Developer shaders / Lit/SSR/SSCS math | PASS | Production shader files и математическая реализация не менялись; отдельные diagnostic assets |
| Non-goals | PASS | Не добавлялись deferred lighting, SSR solver, SSAO/SSGI/TAA, motion generation, compression, render-graph optimizer или unrelated refactoring |

## Tests A–J

Все четыре новых GPU-сценария реально выполнены на Windows Intel, Windows NVIDIA
и Linux llvmpipe. Это не skips и не только компиляция шейдеров.

| Test | Статус | Проверка |
| --- | --- | --- |
| A — Multiple outputs | PASS | Один MRT draw; readback каждого slot |
| B — Mixed formats | PASS | Float/unorm/uint, sampling и exact integer значения; MSAA 1/4 |
| C — Named access | PASS | Named fullscreen/compute input, external name mapping |
| D — Composition | PASS | Два независимых effect instances, original normals/material сохраняются |
| E — Optional resources | PASS | Present/absent, Bool flag, float/uint typed zero; C# и Rune routes |
| F — Mixed pipelines | PASS | Far MRT / near color-only, оба draw orders, secondary outputs zero |
| G — Custom attachments | PASS | UserEnergy R32Uint, UserHeat RGBA8 без фиксированной PBR enum |
| H — Resize | PASS | 16 → 24, dimensions query, descriptor validity, кадры в полёте |
| I — Backward compatibility | PASS | Existing single-output, depth/stencil, identity/MSAA, automatic passes, properties, composition |
| J — Vulkan validation | PASS | Реальные callbacks всех уровней сохранены; 0 ошибок на трёх GPU |

## Сборки и тесты

| Запуск | Exit code | Результат | Лог в artifacts/ |
| --- | --- | --- | --- |
| Native Windows Release x64 | 0 | Build PASS | attachments-native-win-build-final.log |
| Обычный IgdrasilProjectTests Release | 0 | Все исходники включены; 0 errors, 73 existing warnings | attachments-managed-tests-build-final.log |
| Managed selected regression | 0 | 86/86, 0 skipped | attachments-managed-regression.log |
| Windows Intel selected regression | 0 | 28/28, 0 skipped | attachments-intel-verified.log |
| Windows NVIDIA new GPU scenarios | 0 | 4/4, 0 skipped | attachments-nvidia-verified.log |
| Rune solution | 0 | Syntax 37, Compiler 24, LanguageServer 24: 85/85 | attachments-rune-regression.log |
| Native Linux Release x64 | 0 | CMake Built target Bifrost | attachments-native-linux-build-final.log |
| Linux publish | 0 | Portable harness опубликован | attachments-linux-publish-final.log |
| Linux GPU harness | 0 | 4 сценария, ALL_PASS | attachments-linux-gpu-final.log |
| RenderWorkbench final build | 0 | 0 warnings, 0 errors; свежий Bifrost.dll в output | attachments-workbench-build-final.log |
| Дополнительный повтор Linux с новым negative sampler-alias assertion | -1 (frontend остановлен) | NOT EXECUTED: WSL exec завис до запуска harness | attachments-linux-verified.log пуст |

Основной успешный Linux прогон использовал те же финальные production исходники;
после него добавлялась только дополнительная negative assertion в тесте.
Она прошла на Intel/NVIDIA. Основной Linux прогон включал все Tests A–J и Workbench.
В дополнительном повторе даже отдельный `wsl --exec ps` перестал отвечать.
Остановлены только принадлежащие этой проверке зависшие Windows frontends;
глобальный WSL не перезапускался.

### Команды сборки

Из корня репозитория, PowerShell; все перечисленные сборки завершились с кодом 0:

```powershell
& 'D:/VisualStudio/Tools/MSBuild/Current/Bin/MSBuild.exe' Bifrost/Bifrost.vcxproj /p:Configuration=Release /p:Platform=x64 /m /v:minimal
dotnet build IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore
dotnet test Rune/Rune.sln -c Release --no-restore
dotnet build D:/Projects/CSharpProjects/SpaceExplorationProject/RenderWorkbench/RenderWorkbench.csproj -c Release --no-restore
wsl.exe -d Debian --exec cmake --build /mnt/d/Projects/CSharpProjects/IgdrasilEngine/Bifrost/obj/linux-x64/Release -j 4
dotnet publish artifacts/attachment-harness/AttachmentHarness.csproj -c Release -r linux-x64 --self-contained false -o artifacts/attachment-linux
```

Перед Windows native tests актуальная DLL из `Bifrost/bin/x64/Release/`
копировалась в `IgdrasilProjectTests/bin/Release/net8.0/`. После изменения native
struct layout выполнялся полный MSBuild `/t:Rebuild`. Нельзя использовать
новую managed сборку со старой native DLL.

Managed regression запускался через `dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj
-c Release --no-build --filter ...` по классам ForgeAttachmentTests, PackerTests,
ForgeRenderPassTests, ForgeRenderScheduleTests, ForgePropertiesTests,
ForgeAutomaticPassTests, ForgeComputePassTests, RuneShaderDefinitionTests,
GameApplicationTests, SceneRendererTests, ForgeMaterialCompilerTests.
Intel regression включал ForgeAttachmentTests/ForgeAttachmentIntegrationTests,
existing render-target, compute, properties, composition, automatic passes,
automatic camera, identity и view integration tests. Фильтры выбирали тесты,
не исключали исходные файлы из сборки.

Новые GPU-сценарии Windows запускались следующей командой с указанными env:

```powershell
$env:IGDRASIL_TEST_SLANGC = (Resolve-Path 'artifacts/rune-auto-cache-win/slang-2026.23-win-x64-9fce5e31cc45/bin/slangc.exe').Path
$env:IGDRASIL_TEST_WORKBENCH = 'D:/Projects/CSharpProjects/SpaceExplorationProject/RenderWorkbench'
$env:IGDRASIL_TEST_FORGE_LOG = "$PWD/artifacts/attachments-vulkan-repeat.log"
# Для NVIDIA: $env:IGDRASIL_TEST_VULKAN_DEVICE = 'NVIDIA'
dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-build --filter FullyQualifiedName~ForgeAttachmentIntegrationTests
```

Linux harness связывает те же canonical integration test sources. Команда
успешного запуска, WSL Debian (exit code 0):

```bash
cd /mnt/d/Projects/CSharpProjects/IgdrasilEngine
export IGDRASIL_TEST_SLANGC="$PWD/artifacts/rune-auto-cache-linux/slang-2026.23-linux-x64-21235a8cf1af/bin/slangc"
export IGDRASIL_TEST_WORKBENCH=/mnt/d/Projects/CSharpProjects/SpaceExplorationProject/RenderWorkbench
export IGDRASIL_TEST_FORGE_LOG="$PWD/artifacts/attachments-vulkan-linux-final.log"
export LD_LIBRARY_PATH="$PWD/Bifrost/bin/linux-x64/Release"
xvfb-run -a "$PWD/artifacts/multibuild-smoke/dotnet-linux/dotnet" "$PWD/artifacts/attachment-linux/AttachmentHarness.dll"
```

## Vulkan validation и границы проверки

| Platform / device | Errors | Warnings | Лог в artifacts/ |
| --- | --- | --- | --- |
| Windows Intel(R) UHD Graphics | 0 | 43 | attachments-vulkan-intel-verified.log |
| Windows NVIDIA GeForce RTX 3070 Laptop GPU | 0 | 34 | attachments-vulkan-nvidia-verified.log |
| Linux llvmpipe (LLVM 19.1.7, 256 bits) | 0 | 34 | attachments-vulkan-linux-final.log |

Warnings о неиспользуемых vertex attributes диагностических шейдеров не
скрывались; callbacks сохранены. Sampled integer image format исправлен через
`[vk::image_format("unknown")]`, без подавления validation.

Native Windows SHA256:
`74F02D327B93C9A05644B734D05BD68FCDC25CF29FF77013A49FD12E9D7B8200`.
Native Linux SHA256:
`60C574853519B4029929C564ABF4453F9DB62B6AEF9D24405E28C1E2E4ABA289`.

Полный repository-wide test suite — NOT EXECUTED. Запускались перечисленные
целевые наборы; обычный тестовый проект собирался целиком. Аппаратный Linux GPU —
NOT EXECUTED: Linux проверен на software Vulkan. Camera attachments сейчас
single-sample; MSAA 1×/4× проверено через standalone Forge targets.

Документ подготовлен при помощи AI.

