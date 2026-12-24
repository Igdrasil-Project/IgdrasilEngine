---
title: Проверки композиции постэффектов
order: 1
category: Validation
tags: [composition, post-processing, vulkan, regression]
---

## Результат и воспроизведение

Проверено 2026-12-11. Исходный GPU-тест воспроизводил текущие декларации SSR/SSCS:
оба эффекта читали Scene. Вход 0.4, умножение на 0.5, прибавление 0.2 давали
0.6 вместо 0.4. Лог: artifacts/composition-red.log, exit code 1.

Причина: Scene корректно обозначал исходную сцену, но эффекты не читали
накопленный цвет. Существующее перенаправление Window само по себе этого не
исправляло. Глобального смешивания внутренних Order не обнаружено: отдельные
ForgeRenderSchedule уже изолировали порядок, а локальные targets принадлежали
своим pipeline. Эти механизмы сохранены. Изменены явные resource bindings,
контракт Output, регистрация экземпляров и отделён финальный вывод.

Окончательный Windows-набор: 156 passed, 0 failed, 0 skipped, exit code 0.
Файлы тестового проекта не исключались. Это выбранные регрессии, не все тесты
репозитория. TRX: artifacts/composition-results/composition-final.trx;
лог: artifacts/composition-final-regression.log.

## Критерии задачи

| Критерий | Статус | Подтверждение |
| --- | --- | --- |
| 1: текущие файлы authoritative; без Git history/diffs | PASS | Использованы текущие исходники, Git не вызывался |
| 1: инфраструктура scheduling/resource management переиспользована | PASS | ForgeRenderSchedule, pipeline-local targets, native frame snapshots сохранены |
| 1: без ненужного redesign Bifrost и регрессии материалов | PASS | Нативные исходники не менялись; material/scene/lighting/Rune regression tests проходят |
| 1/9: математика и precision parameters SSR/SSCS сохранены | PASS | Сравнение Fragment и Properties с копией до изменения, нормализован только sampler reflected color |
| 1/5: standalone compatibility | PASS | Execute/ExecuteWithTargets, Window и explicit imports сохранены; legacy Window проверен на GPU |
| 2: фактические schedule/bindings исследованы до исправления | PASS | Red GPU readback 0.6, проверка старого ExecuteEffects и импортов обоих шейдеров |
| 2: одинаковые target/pass names и Order | PASS | Два независимых Reflections, SSR и Present; readback локальных targets и точный порядок |
| 3: Geometry → effects → final presentation | PASS | Диагностика фиксирует завершённую geometry, последовательные эффекты и один Composition/Present |
| 3/4: исходные scene color/depth отделены от накопленного цвета | PASS | Scene неизменяемый, Previous накопленный; g/b GPU-каналы подтверждают исходные depth/color |
| 4: дополнительные geometry attachments где доступны | PASS | Существующий ForgeRenderSchedule MRT/ID путь сохранён; custom MRT input index 1 проверен |
| 4: локальные ресурсы изолированы по экземпляру | PASS | Разные pipeline одного определения сохраняют независимые Reflections и Properties |
| 4/5: финальный effect output и presentation resource | PASS | External Output маршрутизируется в ping-pong; отдельный встроенный fullscreen presenter |
| 5: дополнительные явно именованные внешние входы | PASS | Targets + TextureInputs, GPU-проверка Extra с двумя attachments и index 1 |
| 5: Rune semantics без неоднозначных implicit bindings | PASS | Переиспользован External On; Scene/Previous/Output документированы; custom keys проверяются точно |
| 6: порядок регистрации и внутренние зависимости | PASS | A→B=0.4, B→A=0.3; After и одинаковые Order не перемешивают внутренние проходы |
| 6: несколько проходов и экземпляров одного эффекта | PASS | Два двухпроходных экземпляра с разными Factor/Offset, результат 0.05 |
| 6: disabled / empty list | PASS | Отдельные GPU-проверки отключённого эффекта, всех отключённых и пустой цепочки |
| 7: безопасное чередование и отсутствие feedback | PASS | Destination отличается от Previous; Output sampling запрещён; native alias checks сохранены |
| 7: форматы, samples, scale и usage совместимы | PASS | Import validation сохраняет формат/размер/samples и требуемые depth/storage; HDR regression проходит |
| 7: локальные intermediate targets сохранены | PASS | Двухпроходные эффекты и отдельный readback Reflections |
| 7: reuse / resize / frames in flight | PASS | Совместимые ping-pong переиспользуются; шесть замен размеров без промежуточного readback; snapshots удерживают ресурсы |
| 7: без ненужных полноэкранных копирований | PASS | Мигрированные SSR/SSCS сразу пишут Output; один общий финальный вывод, без CPU image copies |
| 8: geometry writes → fragment reads → effect writes → reads → presentation | PASS | Существующие native layout/barrier paths и Vulkan validation на Intel и lavapipe |
| 8: depth остаётся валидным для нескольких читателей | PASS | Геометрическая depth=0.4 читается обоими эффектами и не меняется |
| 8: без routine device-wide idle и подавления ошибок | PASS | Новых native waits нет; validation включена, ошибки не фильтруются |
| 9: SSR и SSCS вместе, отключение, настройка порядка | PASS | Реальные файлы Workbench выполнены в обоих порядках, с отключением каждого эффекта |
| 9: reflection samples original color независимо от accumulated base | PASS | OriginalSceneColor property явно привязано к Scene, RuneColor читает Previous |
| 10 A: нет эффектов | PASS | Geometry 0.4 выводится напрямую |
| 10 B: один детерминированный эффект | PASS | 0.4 × 0.5 = 0.2 |
| 10 C: некоммутативная последовательность | PASS | A→B=0.4, B→A=0.3; tolerance 0.012 для RGBA8 |
| 10 D: одинаковые local names | PASS | Первый Reflections=0.2, второй=0.4 одновременно |
| 10 E: несколько экземпляров | PASS | Раздельные pipeline/Properties одного Rune определения |
| 10 F: общая original depth | PASS | Readback g=0.4 после обоих эффектов |
| 10 G: multipass + независимый эффект | PASS | SSR→Present каждого экземпляра выполняется целиком до следующего |
| 10 H: resize viewport | PASS | 96×64 / scale 0.5, 65×49 / scale 0.5, 64×48 / scale 1; проверка SceneSize и всех пикселей |
| 10 I: Vulkan validation | PASS | 0 Error/Fatal/Validation Error в Windows и Linux журналах |
| 10 J: Workbench integration | PASS | SSR→SSCS, SSCS→SSR, no-SSR, no-SSCS; настоящий loader загрузил сцену и штатно закрылся |
| 11: development diagnostics | PASS | CompositionDiagnostics + PassExecuted: порядок, disabled, проходы, входы, выходы, ownership, final source |
| 12: Rune и Forge docs, минимальный пример | PASS | Новый composition guide, навигация Rune/Forge и runtime guide; пример скомпилирован Slang |
| 13: non-goals | PASS | Нет новых SSR/SSCS алгоритмов, deferred/G-buffer/backend или общей переделки render graph/ECS |
| 14: реализация, routing, migration, tests, Workbench, docs | PASS | Указанные исходники и журналы в рабочем дереве |
| Полная пересборка native Bifrost в этой задаче | NOT EXECUTED | Native sources не менялись; реальные текущие win-x64/linux-x64 библиотеки использованы GPU-тестами |
| Все тесты репозитория без фильтра | NOT EXECUTED | Выполнен явно выбранный rendering/runtime/packing набор из 156 тестов |

Camera convenience path по-прежнему single-sample, один исходный color attachment.
Произвольные geometry MRT/MSAA/ID обслуживаются существующим lower-level
ForgeRenderSchedule, а не новым G-buffer. Для самостоятельного запуска мигрированных
SSR/SSCS теперь нужны явные Scene/Previous/Output imports и original color property
у SSR. Старые standalone pipelines с Window не мигрируются автоматически.

## Сборки и команды

Рабочий каталог: D:/Projects/CSharpProjects/IgdrasilEngine. TEMP/TMP для команд
установлены в artifacts/native-build-temp. IGDRASIL_TEST_SLANGC указывает на
artifacts/.tool-cache/slang/2026.23/win-x64/bin/slangc.exe,
IGDRASIL_TEST_VULKAN_DEVICE=Intel, DISABLE_RTSS_LAYER=1,
IGDRASIL_TEST_WORKBENCH — каталог текущего RenderWorkbench.

~~~powershell
$filter = [IO.File]::ReadAllText((Join-Path $PWD 'artifacts/composition-test-filter.txt'))
dotnet test IgdrasilProjectTests/IgdrasilProjectTests.csproj -c Release --no-restore --filter $filter --logger 'trx;LogFileName=composition-final.trx' --results-directory artifacts/composition-results
dotnet build D:/Projects/CSharpProjects/SpaceExplorationProject/RenderWorkbench/RenderWorkbench.csproj -c Release --no-restore
dotnet publish artifacts/render-target-smoke/RenderTargetSmoke.csproj -c Release -r linux-x64 --self-contained false --no-restore -o artifacts/render-architecture-linux
~~~

Все три команды завершились с exit code 0. Финальная сборка Workbench:
0 ошибок, 0 предупреждений. Обычная сборка тестового проекта сохраняет
существующие предупреждения legacy-кода. Linux harness связывает тот же
ForgeCompositionScenario и ForgeScenePostProcessScenario из центрального тестового
проекта; это не отдельная альтернативная реализация тестов.

Linux run: WSL Debian, Xvfb, lavapipe, Vulkan validation; каждый из режимов
composition и workbench выполнен так:

~~~bash
root=/mnt/d/Projects/CSharpProjects/IgdrasilEngine
xvfb-run -a env -u WAYLAND_DISPLAY \
  VK_ICD_FILENAMES=/usr/share/vulkan/icd.d/lvp_icd.json \
  IGDRASIL_TEST_FORGE_LOG="$root/artifacts/composition-linux-final-validation.log" \
  LD_LIBRARY_PATH="$root/Bifrost/bin/linux-x64/Release" \
  "$root/artifacts/multibuild-smoke/dotnet-linux/dotnet" \
  "$root/artifacts/render-architecture-linux/RenderTargetSmoke.dll" \
  "$root/artifacts/.tool-cache/slang/2026.23/linux-x64/bin/slangc" \
  /mnt/d/Projects/CSharpProjects/SpaceExplorationProject/RenderWorkbench validation composition
~~~

Итог exit code 0, COMPOSITION_A_TO_I_OK и все четыре WORKBENCH mode сообщения.
Логи: artifacts/composition-linux-build.log и
artifacts/composition-linux-final-run.log.

Настоящий Windows loader запущен через smoke-harness workbench-live с реальным
RenderWorkbench/bin/Release/net8.0/RenderWorkbench.dll. После трёх OnUpdate
вызван Igdrasil.Exit, сцена штатно выгружена: WORKBENCH_LIVE_BOOT_OK, exit 0.
Лог: artifacts/composition-live-run.log. Этот дополнительный запуск использовал
обычную конфигурацию loader; validation отдельно проверена тестовыми сценариями.

Пример Rune из руководства скомпилирован: RUNE_DOCUMENTATION_EXAMPLE_OK,
exit 0, artifacts/composition-doc-compile.log. Встроенный presenter прекомпилирован
Slang 2026.23 из IgdrasilRuntime/Shaders/composition.vert.slang и
composition.frag.slang с -entry main -target spirv -stage vertex/fragment;
обе команды exit 0, SPIR-V встроен в Runtime assembly.

## Vulkan и сохранение алгоритмов

artifacts/composition-regression-validation.log,
artifacts/composition-workbench-validation.log и
artifacts/composition-linux-final-validation.log содержат 0 ошибок validation.
Предупреждения о неиспользуемых vertex attributes остаются видимыми. Логи
накопительные и содержат несколько прогонов: число Warning не является числом
уникальных дефектов. Они не подавлялись ради зелёного результата.

artifacts/composition-shader-routing-check.log подтверждает сравнение с копиями
исходных файлов до изменения. Численный Fragment совпадает побайтно после
нормализации единственной замены типа выборки RuneSampleColor(bestUv) на
OriginalSceneColor.SampleLevel(bestUv, 0) у SSR. Исходные Properties, включая
параметры точности/SoftMix/solver, совпадают после удаления добавленного
Texture2D binding и нормализации whitespace. SSCS Fragment не менялся.

См. [контракт и примеры](../).
