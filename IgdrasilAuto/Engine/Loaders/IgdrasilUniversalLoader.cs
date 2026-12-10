using IgdrasilEngine.Engine.IO;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.Runtime.Task;
using IgdrasilEngine.Engine.Runtime.Task.Tasks;
using IgdrasilLogging.Engine.Logging;

namespace IgdrasilEngine.Engine.Loaders;

public static class IgdrasilUniversalLoader
{
    public static string RootPath = "root.bin";

    private static IAssetBundleSerializer _serializer;
    private static Dictionary<string, AssetRegistry.Item> _registry;
    private static ILogger _logger;
    
    public static void Initialize(IAssetBundleSerializer serializer)
    {
        _serializer = serializer;
        var bundle = serializer.Deserialize(File.ReadAllBytes(RootPath));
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
                var bundle = _serializer.Deserialize(File.ReadAllBytes(bundlePath));
                if (bundle == null) throw new Exception($"Failed to load bundle {bundlePath}!");
                foreach (var item in items)
                {
                    _logger.Info($"Loading asset {item.AssetPath}...");
                    if (!bundle.TryDeserialize(item.Guid, out var obj)) continue;
                    if (obj == null) continue;
                    Igdrasil.AssetManager.LoadAsset(item.AssetPath, obj);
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
