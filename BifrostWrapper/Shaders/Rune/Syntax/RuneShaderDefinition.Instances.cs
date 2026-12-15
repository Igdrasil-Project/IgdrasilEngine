using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

public partial class RuneShaderDefinition
{
    [SerializableField] private List<RuneInstanceSchema> _instanceSchemas = [];
    [SerializableField] private List<RuneLinkedImplementation> _linkedImplementations = [];

    /// <inheritdoc />
    public IReadOnlyList<RuneInstanceSchema> InstanceSchemas => _instanceSchemas.AsReadOnly();
    /// <inheritdoc />
    public IReadOnlyList<RuneLinkedImplementation> LinkedImplementations => _linkedImplementations.AsReadOnly();

    internal static IReadOnlyList<RuneInstanceSchema> GetInstanceSchemas(IEnumerable<RuneModuleSource> modules) =>
        modules.Where(module => module.InstanceProperties.Count != 0).OrderBy(module => module.Name, StringComparer.Ordinal)
            .Select((module, index) => new RuneInstanceSchema(module.Name, checked((uint)index + 1), module.InstanceProperties)).ToArray();

    private void LinkInstanceSchemas()
    {
        _instanceSchemas = GetInstanceSchemas(_modules).ToList();
        if (_instanceSchemas.Count == 0) return;
        if (_properties.Any(property => property.Type == ShaderPropertyType.StorageBuffer || property.Name == ForgeRuneInstanceLayout.StorageProperty))
            throw new FormatException("InstanceProperties use the Forge storage-buffer binding. Remove the conflicting global StorageBuffer or InstanceData property.");
        _properties.Add(new ShaderPropertyDefinition(ShaderPropertyType.StorageBuffer, ForgeRuneInstanceLayout.StorageProperty, "\"\""));
    }
}
