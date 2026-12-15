namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

public interface IShaderDefinitionSource
{
    string? Name { get; }
    IReadOnlyList<ShaderPropertyDefinition> Properties { get; }
    IReadOnlyList<ShaderBindingDefinition> Bindings { get; }
    IReadOnlyList<ShaderPassDefinition> Passes { get; }
    /// <summary>Optional named targets for automatic multi-pass execution.</summary>
    IReadOnlyList<ShaderRenderTargetDefinition> RenderTargets => [];
    /// <summary>Linked module schemas for typed instance data.</summary>
    IReadOnlyList<RuneInstanceSchema> InstanceSchemas => [];
    /// <summary>Named implementations available for runtime dispatch.</summary>
    IReadOnlyList<RuneLinkedImplementation> LinkedImplementations => [];
    IReadOnlyList<ShaderScript> Scripts { get; }
}
