using IgdrasilEngine.Engine;
using IgdrasilEngine.Engine.Exceptions;
using IgdrasilEngine.Engine.IO;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;
using IgdrasilEngine.Engine.Loaders;
using IgdrasilEngine.Engine.Utils.Structures;
using System.Reflection;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using YamlDotNet.RepresentationModel;

namespace IgdrasilEngine.Editor.Tools;

public sealed class AssetBuildPipeline
{
    private readonly AssetIndex _assetIndex;
    private readonly AssetBuildPipelineOptions _options;
    private readonly List<IAssetImporter> _importers;
    private readonly List<IPackingRule> _packingRules;
    private readonly Dictionary<string, AssetImportResult> _validatedImports = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AssetBundle> _bundleBuffer = new(StringComparer.OrdinalIgnoreCase);
    private GL? _graphicsApi;

    public AssetBuildPipeline(
        AssetIndex assetIndex,
        AssetBuildPipelineOptions? options = null,
        IEnumerable<IAssetImporter>? importers = null,
        IEnumerable<IPackingRule>? packingRules = null)
    {
        _assetIndex = assetIndex;
        _options = options ?? new AssetBuildPipelineOptions();
        _importers = importers?.ToList() ?? CreateDefaultImporters();
        _packingRules = packingRules?
            .OrderByDescending(rule => rule.Priority)
            .ToList() ?? [];
    }

    public bool PackAssets(string outputDirectory, IAssetBundleSerializer serializer, string rootBundleName = "assets")
    {
        if (!Directory.Exists(_assetIndex.AssetDirectory))
            return false;

        _bundleBuffer.Clear();
        _validatedImports.Clear();

        ValidateScrollAssets();

        IWindow? window = null;
        if (_options.CompileShaders)
        {
            window = Window.Create(new WindowOptions
            {
                IsVisible = false,
                Size = new Vector2D<int>(1, 1),
                Title = string.Empty,
                VideoMode = VideoMode.Default,
                API = GraphicsAPI.Default
            });
            window.Initialize();
            _graphicsApi = GL.GetApi(window);
        }

        try
        {
            var registry = new AssetRegistry();
            foreach (var (relativePath, (guid, _, properties)) in _assetIndex.Assets)
            {
                var sourcePath = _assetIndex.FromAssetPath(relativePath);
                var initialName = Path.GetFileNameWithoutExtension(sourcePath);
                var import = ImportAsset(sourcePath, properties, initialName);
                if (import.Asset is null)
                    continue;

                var packingContext = new AssetPackingContext
                {
                    Guid = guid,
                    SourcePath = sourcePath,
                    RelativePath = relativePath,
                    Name = import.Name,
                    Properties = properties,
                    Asset = import.Asset
                };

                var bundleName = PackIntoBundle(packingContext, rootBundleName);
                registry.AddItem(new AssetRegistry.Item(
                    guid,
                    GetRegistryPath(relativePath, import),
                    import.Name,
                    import.Type,
                    $"{bundleName}.bin") { ShaderCompilation = import.ShaderCompilation });
            }

            PackIntoBundle(
                new AssetPackingContext
                {
                    Guid = Guid.Empty,
                    SourcePath = Path.Combine(_assetIndex.AssetDirectory, rootBundleName),
                    RelativePath = rootBundleName,
                    Name = Path.GetFileNameWithoutExtension(rootBundleName),
                    Properties = new YamlMappingNode
                    {
                        { "Type", "Container" },
                        { "Content", "Registry" }
                    },
                    Asset = registry
                },
                rootBundleName);
            foreach (var (name, bundle) in _bundleBuffer)
                File.WriteAllBytes(Path.Combine(outputDirectory, $"{name}.bin"), serializer.Serialize(bundle));
        }
        finally
        {
            if (_graphicsApi is not null)
            {
                _graphicsApi.Dispose();
                _graphicsApi = null;
            }

            if (window is not null)
            {
                window.Close();
                window.Dispose();
            }
        }

        return true;
    }

    public object? GetAsset(string assetPath, out string name)
    {
        _validatedImports.Clear();
        var fullPath = _assetIndex.FromAssetPath(assetPath);
        name = Path.GetFileNameWithoutExtension(fullPath);
        var properties = _assetIndex.GetProperties(assetPath)
                         ?? throw new InvalidOperationException($"Asset properties were not found for '{assetPath}'.");
        return ImportAsset(fullPath, properties, name).Asset;
    }

    public void LoadAssetsIntoStaticLoader()
    {
        _validatedImports.Clear();
        ValidateScrollAssets();
        var bundleField = typeof(IgdrasilStaticLoader)
            .GetField("Bundle", BindingFlags.NonPublic | BindingFlags.Static);
        var bundle = bundleField?.GetValue(null) as AssetBundle
                     ?? throw new WhatTheFuckException("IgdrasilStaticLoader does not expose the internal Bundle field.");

        var registry = new AssetRegistry();
        foreach (var (relativePath, (guid, _, properties)) in _assetIndex.Assets)
        {
            var sourcePath = _assetIndex.FromAssetPath(relativePath);
            var initialName = Path.GetFileNameWithoutExtension(sourcePath);
            var import = ImportAsset(sourcePath, properties, initialName);
            if (import.Asset is null)
                continue;

            if (import.Asset is not AssetBundle nestedBundle)
            {
                bundle.Serialize(guid, import.Asset);
            }
            else
            {
                foreach (var (key, type) in nestedBundle.Types)
                    bundle.Types.Add(key, type);
                foreach (var nestedGuid in nestedBundle.Guids)
                    bundle.Add(nestedBundle[nestedGuid]);
            }

            registry.AddItem(new AssetRegistry.Item(
                guid,
                GetRegistryPath(relativePath, import),
                import.Name,
                import.Type,
                bundle: null) { ShaderCompilation = import.ShaderCompilation });
        }

        bundle.Serialize(Guid.Empty, registry);
    }

    private static string GetRegistryPath(string path, AssetImportResult result)
    {
        path = path.Replace('\\', '/');
        // Keep markup and styles distinct even when their file stems match.
        return result.Type == "text"
            ? path
            : Path.ChangeExtension(path, null);
    }

    private AssetImportResult ImportAsset(string sourcePath, YamlMappingNode properties, string currentName)
    {
        if (_validatedImports.TryGetValue(sourcePath, out var validated)) return validated;
        var assetType = (properties["Type"] as YamlScalarNode)?.Value
                        ?? throw new NotSupportedException($"Asset type is not defined for '{sourcePath}'.");
        var context = new AssetImportContext
        {
            SourcePath = sourcePath,
            Properties = properties,
            AssetType = assetType,
            CompileShaders = _options.CompileShaders,
            PackCode = _options.PackCode,
            CurrentName = currentName,
            GraphicsApi = _graphicsApi,
            VulkanShaderCompiler = _options.VulkanShaderCompiler
        };

        var importer = _importers.FirstOrDefault(candidate => candidate.CanImport(context))
                       ?? throw new NotSupportedException($"Unknown asset type: {assetType}");
        var result = importer.Import(context);
        _validatedImports[sourcePath] = result;
        return result;
    }

    private string PackIntoBundle(AssetPackingContext context, string defaultBundleName)
    {
        var selectedName = defaultBundleName;
        foreach (var rule in _packingRules)
            selectedName = rule.PackTo(context, selectedName, _bundleBuffer.Keys);

        if (!_bundleBuffer.TryGetValue(selectedName, out var bundle))
        {
            bundle = new AssetBundle();
            _bundleBuffer[selectedName] = bundle;
        }

        if (context.Asset is not AssetBundle nestedBundle)
        {
            bundle.Serialize(context.Guid, context.Asset);
        }
        else
        {
            foreach (var (key, type) in nestedBundle.Types)
                bundle.Types.Add(key, type);
            foreach (var nestedGuid in nestedBundle.Guids)
                bundle.Add(nestedBundle[nestedGuid]);
        }

        return selectedName;
    }

    private void ValidateScrollAssets()
    {
        if (!_assetIndex.Assets.Keys.Any(path => Path.GetExtension(path).Equals(".scroll", StringComparison.OrdinalIgnoreCase))) return;
        // Use the same importers, canonical keys and packaging policy as the actual build.
        var assets = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (relativePath, (_, _, properties)) in _assetIndex.Assets)
        {
            var source = _assetIndex.FromAssetPath(relativePath);
            var result = ImportAsset(source, properties, Path.GetFileNameWithoutExtension(source));
            if (result.Asset is null) continue;
            var key = GetRegistryPath(relativePath, result);
            if (!assets.TryAdd(key, result.Asset)) throw new IgdrasilEngine.Engine.Bifrost.Scroll.ScrollException([new("SCROLL2010", $"Ambiguous asset identity '{key}' at '{source}'.", new(source))]);
        }
        object? Lookup(string key) => assets.GetValueOrDefault(key);
        var resolver = new IgdrasilEngine.Engine.Bifrost.Scroll.ScrollResolver(Lookup,
            (key, property) => IgdrasilEngine.Engine.Rendering.ScrollAssets.ValidateTexture(key, property, Lookup(key)));
        foreach (var (key, asset) in assets)
            if (asset is IgdrasilEngine.Engine.Bifrost.Scroll.ScrollAsset scroll)
            {
                var resolved = resolver.Resolve(key);
                try
                {
                    _ = new IgdrasilEngine.Engine.Bifrost.Forge.ForgeParameterLayout(resolved.ShaderDefinition.Properties);
                    _ = new IgdrasilEngine.Engine.Bifrost.Forge.ForgeRenderPipelinePlan(resolved.ShaderDefinition);
                }
                catch (Exception error) when (error is ArgumentException or NotSupportedException)
                {
                    throw new IgdrasilEngine.Engine.Bifrost.Scroll.ScrollException([new("SCROLL2011", $"Scroll '{key}' requires an unsupported/invalid Forge pipeline: {error.Message}",
                        resolved.Document.SourceLocations.GetValueOrDefault("shader") ?? new(scroll.SourcePath))]);
                }
            }
    }

    private static List<IAssetImporter> CreateDefaultImporters() =>
    [
        new ScrollAssetImporter(),
        new ContainerAssetImporter(),
        new AudioAssetImporter(),
        new RuneShaderAssetImporter(),
        new CompiledShaderAssetImporter(),
        new ImageAssetImporter(),
        new TextAssetImporter(),
        new CodeAssetImporter(),
        new FontAssetImporter(),
        new BinaryAssetImporter()
    ];
}

