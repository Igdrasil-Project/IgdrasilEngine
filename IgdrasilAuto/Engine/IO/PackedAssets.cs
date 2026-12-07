using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;

namespace IgdrasilEngine.Engine.IO;

/// <summary>Reads typed source assets from a packed registry and opens child bundles only when needed.</summary>
public sealed class PackedAssets
{
    private readonly string _directory;
    private readonly Dictionary<string, AssetRegistry.Item> _items;
    private readonly Dictionary<string, AssetBundle.AssetBundle> _bundles = new(StringComparer.OrdinalIgnoreCase);
    private readonly AssetBundleBinarySerializer _serializer = new();

    /// <summary>Opens the root binary package produced by the project asset builder.</summary>
    public PackedAssets(string rootPath)
    {
        var path = Path.GetFullPath(rootPath);
        _directory = Path.GetDirectoryName(path) ?? throw new ArgumentException("Expected a root package file.", nameof(rootPath));
        var root = OpenBundle(Path.GetFileName(path));
        var registry = root.Deserialize(Guid.Empty) as AssetRegistry
            ?? throw new InvalidDataException($"Missing asset registry in '{path}'.");
        _items = registry.Items.ToDictionary(item => Normalize(item.AssetPath), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Reads an asset by registry key. UI source keys include their extension.</summary>
    public bool TryRead<T>(string key, out T asset)
    {
        key = Normalize(key);
        if (!_items.TryGetValue(key, out var item))
        {
            // Older UI bundles stripped the source extension.
            var extension = Path.GetExtension(key).ToLowerInvariant();
            if (extension is ".itml" or ".html" or ".css")
                _items.TryGetValue(Path.ChangeExtension(key, null), out item);
        }

        if (item?.Bundle is { } bundle && OpenBundle(bundle).TryDeserialize(item.Guid, out var value) && value is T typed)
        {
            asset = typed;
            return true;
        }

        asset = default!;
        return false;
    }

    private AssetBundle.AssetBundle OpenBundle(string name)
    {
        if (_bundles.TryGetValue(name, out var bundle)) return bundle;
        if (name != Path.GetFileName(name) || name is "." or ".." || string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException($"Invalid bundle file name '{name}'.");

        bundle = _serializer.Deserialize(File.ReadAllBytes(Path.Combine(_directory, name)))
            ?? throw new InvalidDataException($"Cannot deserialize bundle '{name}'.");
        _bundles.Add(name, bundle);
        return bundle;
    }

    private static string Normalize(string key) => key.Replace('\\', '/');
}
