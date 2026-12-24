using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.IO;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.Runtime.Task;
using IgdrasilEngine.Engine.Runtime.Task.Tasks;
using IgdrasilLogging.Engine.Logging;

namespace IgdrasilEngine.Engine.Loaders;

public static class IgdrasilUniversalLoader
{
    public static string RootPath = "root.bin";

    private static IAssetBundleSerializer _serializer = null!;
    private static string _packageDirectory = null!;
    private static readonly object ShaderPublication = new();
    private static Dictionary<string, AssetRegistry.Item> _registry = null!;
    private static ILogger _logger = null!;
    
    public static void Initialize(IAssetBundleSerializer serializer)
    {
        _serializer = serializer;
        var rootPath = Path.GetFullPath(RootPath);
        _packageDirectory = Path.GetDirectoryName(rootPath)!;
        var bundle = ReadBundle(Path.GetFileName(rootPath));
        if (bundle is null) throw new Exception($"Failed to load root package {RootPath}!");
        if (bundle.Deserialize(Guid.Empty) is not AssetRegistry registry)
            throw new NullReferenceException("Failed to load asset registry!");
        _registry = registry.Items.ToDictionary(x => x.AssetPath, x => x);
        _logger = Igdrasil.GetLogger("Universal Resource Loader");
        TaskManager.AddTask(new SimpleTask(BackgroundResourceLoader, () => true, () => false, false)
        {
            Category = TaskCategory.Loading,
            Priority = TaskPriority.Normal
        });
    }

    /// <summary>Prepares packaged shader assets for Forge without creating graphics resources.</summary>
    /// <param name="action">Receives completed fraction and the asset key, or an empty key if there is no work.</param>
    /// <param name="compiler">Compiler for packaged shader source.</param>
    /// <param name="include">Optional filter receiving asset keys.</param>
    /// <param name="cancellationToken">Stops the warmup between stages or assets.</param>
    public static void PrecompileShaders(Action<float, string> action, ForgeMaterialCompiler compiler,
        Predicate<string>? include = null, System.Threading.CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(compiler);
        cancellationToken.ThrowIfCancellationRequested();
        var shaders = _registry.Where(pair =>
            pair.Value.Bundle != null && pair.Value.ShaderCompilation != ShaderCompilationMode.OnDemand &&
            (string.Equals(pair.Value.Type, "shader", StringComparison.OrdinalIgnoreCase) ||
                (pair.Value.Type == null && pair.Value.AssetPath.StartsWith("Shaders/", StringComparison.OrdinalIgnoreCase))) &&
            (include == null || include(pair.Value.AssetPath))).ToArray();
        if (shaders.Length == 0)
        {
            action(1f, string.Empty);
            return;
        }

        _logger.Info($"Preparing {shaders.Length} shader assets...");
        var completed = 0;
        foreach (var group in shaders.GroupBy(item => item.Value.Bundle!))
        {
            AssetBundle? bundle = null;
            foreach (var item in group)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Igdrasil.AssetManager.TryGetAsset<SpirVShaderDefinition>(item.Value.AssetPath, out _))
                {
                    bundle ??= ReadBundle(group.Key);
                    if (bundle.Deserialize(item.Value.Guid) is IShaderDefinitionSource definition)
                    {
                        var compiled = compiler.Precompile(definition, warning: message => _logger.Warning(message),
                            cancellationToken: cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                        lock (ShaderPublication)
                            Igdrasil.AssetManager.LoadAsset(item.Key, compiled);
                    }
                    else if (item.Value.Type != null)
                        throw new InvalidDataException($"Asset '{item.Key}' in '{group.Key}' is not a shader definition.");
                }
                action((float)++completed / shaders.Length, group.Key);
            }
        }
    }

    private static AssetBundle ReadBundle(string name)
    {
        var data = File.ReadAllBytes(Path.Combine(_packageDirectory, name));
        lock (_serializer)
            return _serializer.Deserialize(data) ?? throw new InvalidDataException($"Failed to load asset bundle '{name}'.");
    }

    private static readonly Dictionary<string, List<AssetRegistry.Item>> RequestedResources = [];
    
    private static void BackgroundResourceLoader()
    {
        if (Igdrasil.AssetManager.RequestedAssets.Count > 0)
        {
            RequestedResources.Clear();
            foreach (var requestedAsset in Igdrasil.AssetManager.RequestedAssets)
                if (_registry.TryGetValue(requestedAsset, out var item))
                {
                    if (item.Bundle == null) throw new Exception($"Failed to load asset {requestedAsset}!");
                    if (!RequestedResources.TryGetValue(item.Bundle, out var list))
                        RequestedResources[item.Bundle] = list = [];
                    list.Add(item);
                }
                else throw new Exception($"Failed to load asset {requestedAsset}!");

            foreach (var (bundlePath, items) in RequestedResources)
            {
                _logger.Info($"Loading asset bundle {bundlePath}...");
                var bundle = ReadBundle(bundlePath);
                foreach (var item in items)
                {
                    _logger.Info($"Loading asset {item.AssetPath}...");
                    if (!bundle.TryDeserialize(item.Guid, out var obj)) continue;
                    switch (obj)
                    {
                        case null:
                            break;
                        case IShaderDefinitionSource:
                        {
                            lock (ShaderPublication)
                                if (!Igdrasil.AssetManager.TryGetAsset<SpirVShaderDefinition>(item.AssetPath, out _))
                                    Igdrasil.AssetManager.LoadAsset(item.AssetPath, obj);
                            break;
                        }
                        default:
                            Igdrasil.AssetManager.LoadAsset(item.AssetPath, obj);
                            break;
                    }
                }
            }
        }

        TaskManager.AddTask(new SimpleTask(BackgroundResourceLoader, () => true, () => false, false)
        {
            Category = TaskCategory.Loading,
            Priority = TaskPriority.Normal
        });
    }
}
