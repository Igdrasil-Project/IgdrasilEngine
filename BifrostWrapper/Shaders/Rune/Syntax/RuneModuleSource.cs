using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

/// <summary>A source snapshot of one linked Rune module.</summary>
public sealed class RuneModuleSource
{
    [SerializableField] public string Name { get; private set; }
    [SerializableField] public string Document { get; private set; }
    [SerializableField] public string Code { get; private set; }
    [SerializableField] public int FirstLine { get; private set; }
    [SerializableField] private readonly List<ShaderPropertyDefinition> _properties;
    [SerializableField] private readonly List<ShaderBindingDefinition> _bindings;

    [SerializableField] private readonly List<ShaderPropertyDefinition> _instanceProperties = [];
    /// <summary>Numeric properties declared on individual module instances.</summary>
    public IReadOnlyList<ShaderPropertyDefinition> InstanceProperties => _instanceProperties.AsReadOnly();

    public IReadOnlyList<ShaderPropertyDefinition> Properties => _properties;
    public IReadOnlyList<ShaderBindingDefinition> Bindings => _bindings;

    private RuneModuleSource() : this("", "", "", 0, [], []) { }

    internal RuneModuleSource(string name, string document, string code, int firstLine,
        List<ShaderPropertyDefinition> properties, List<ShaderBindingDefinition> bindings,
        List<ShaderPropertyDefinition>? instanceProperties = null)
    {
        Name = name;
        Document = document;
        Code = code;
        FirstLine = firstLine;
        _properties = properties;
        _bindings = bindings;
        if (instanceProperties is not null) _instanceProperties = instanceProperties;
    }
}
