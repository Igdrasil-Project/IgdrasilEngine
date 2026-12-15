using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Linked module instance schema, retained with source and compiled shader assets.</summary>
public sealed class RuneInstanceSchema
{
    [SerializableField] public string Module { get; private set; }
    [SerializableField] internal uint Tag { get; private set; }
    [SerializableField] private readonly List<ShaderPropertyDefinition> _properties;
    public IReadOnlyList<ShaderPropertyDefinition> Properties => _properties.AsReadOnly();

    private RuneInstanceSchema() : this("", 0, []) { }

    internal RuneInstanceSchema(string module, uint tag, IEnumerable<ShaderPropertyDefinition> properties)
    {
        Module = module;
        Tag = tag;
        _properties = properties.ToList();
    }
}
