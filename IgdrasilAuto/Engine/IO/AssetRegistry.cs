using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.IO;

public class AssetRegistry
{
    [SerializableField] private readonly List<Item> _items = [];
    public IReadOnlyList<Item> Items => _items;
    
    public void AddItem(Item item) => 
        _items.Add(item);
    
    public class Item(Guid guid, string assetPath, string name, string? type, string? bundle)
    {
        public Item(Guid guid, string assetPath, string name, string? bundle = null)
            : this(guid, assetPath, name, null, bundle) { }

        [SerializableField] public ShaderCompilationMode ShaderCompilation { get; init; }
        [SerializableField] public Guid Guid { get; private set; } = guid;
        [SerializableField] public string AssetPath { get; private set; } = assetPath;
        [SerializableField] public string Name { get; private set; } = name;
        [SerializableField] public string? Type { get; private set; } = type;
        [SerializableField] public string? Bundle { get; private set; } = bundle;
    }
}