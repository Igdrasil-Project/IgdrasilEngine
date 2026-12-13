---
title: Scroll — аудит интеграции
order: 1
category: Architecture
tags: [scroll, assets, forge, architecture]
---

## Stage 0: факты текущего дерева

Аудит выполнен по рабочим файлам, без Git history/diffs. Production shaders не менялись.

| Вопрос | Существующая инфраструктура и решение |
|---|---|
| Rune definitions | BifrostWrapper RuneShaderDefinition/IShaderDefinitionSource, общий parser, Properties и metadata. Asset importers сохраняют raw Rune либо SpirVShaderDefinition; канонический ключ задаёт AssetRegistry. |
| Texture assets | ImageAsset в IgdrasilAuto; ImageAsset.Decode → RawImage → ForgeContext.CreateTexture; GPU ownership у ForgeAssetCache. Есть ForgeContext white/black/normal и проверки SRGB/Linear/NormalMap/mips. |
| Discovery | AssetIndex.Synchronize рекурсивно индексирует assetDirectory, определяет Type по extension и назначает Guid. Добавлен Scroll Type. |
| Packaging | ProjectAssetPackager → AssetBuildPipeline → importers/packing rules → существующий AssetBundleBinarySerializer и AssetRegistry. Политика включает все импортируемые ассеты root, разделяя их по bundles; reachability pruning не применяется. |
| Runtime | IAssetManager LoadAsset/TryGetAsset/RequestAsset; ForgeAssetManager хранит definitions, ForgeAssetCache отдельно владеет GPU resources. Static/universal loaders десериализуют registry keys, Scroll не создаёт новый реестр. |
| Factories | ForgeContext.CreateRenderPipeline, ForgeMaterialCompiler, ForgeRenderPipelinePlan и ForgeParameters общие для graphics/compute. ScenePostEffect оборачивает caller-owned pipeline. MeshRenderer уже имеет RenderPipelineAsset. |
| Metadata | ShaderPropertyDefinition.CreateDefaultValue/ValidateValue и ShaderPropertyMetadata. Сохранены parser, setters, Enum labels/values, Clamp и resource requirements. |
| YAML | YamlDotNet 17.1.0 уже используется IgdrasilCore/AssetIndex/manifest serializers; MIT. Тот же version подключён к headless BifrostWrapper, arbitrary object deserialization не используется. |
| Ownership/unload | Scroll definitions не IDisposable и не владеют GPU. Clear разгружает definitions по существующему контракту; pipelines, cache и retained textures освобождаются существующим Dispose. |
| Reload/dependencies | Общего watcher/graph invalidation для engine assets не найдено. Shader artifact caching есть; полноценного incremental asset builder нет. Scroll возвращает explicit transitive Dependencies, свежая resolution перечитывает source. |
| IDE | Общий stdio RuneLanguageServer и два тонких LSP клиента с shared TextMate resources. Добавлена маршрутизация .scroll вместо отдельного сервера или Rider semantic analyzer. |
| Manifest/embedded | Существующий builder уже обрабатывает assetDirectory, profiles/targets, bundles и precompileShaders. Scroll переносится внутри имеющегося bundle; новый manifest format/embedded registry не нужен. |
| Tests | Центральные NUnit тесты в IgdrasilProjectTests; headless Rune projects линкуют canonical файлы. Есть actual VS Code/Rider harness и Vulkan validation/readback integration tests. |

## План и реализованные точки подключения

1. Headless model/parser/writer и Rune-driven typed resolver в BifrostWrapper/Scroll.
2. Forge adapter с independent instances и staged atomic Apply; IAssetManager extensions
   в IgdrasilAuto, где уже расположен ImageAsset. Не добавлена зависимость Runtime → Auto:
   направление Auto → Runtime сохранено.
3. Scroll importer, discovery и validation до записи bundles. Definition imports
   переиспользуются в пределах build operation; повторный editor GetAsset не берёт stale import.
4. Проверки source-free package round trip, split bundles, GPU graphics/compute/effect и
   прежних manual APIs; только затем общий LSP и IDE integration.
5. Workspace lookup использует canonical file keys и unsaved overlays. Runtime lookup
   использует существующий IAssetManager; оба вызывают один ScrollResolver.
6. Language server/client packages 0.8.0, отдельный diagnostic demo и normative docs.

ScrollResolver instanceTypes принимает явный набор поддерживаемых категорий для будущих
адаптеров. Поставляемая Forge factory выполняет только Pipeline. Material, PostEffect,
Preset как отдельные значения type сейчас не поддерживаются; их сценарии используют
Pipeline в соответствующем существующем scene API.

Расширение GPU layout для Double/String, integer image asset codecs, общий hot reload,
incremental builder и interning native pipelines намеренно не входят в новую реализацию.
Ограничения и интеграционные точки описаны в [спецификации](../).

Изменения подготовлены при помощи AI.
