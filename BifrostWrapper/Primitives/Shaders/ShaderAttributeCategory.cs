namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Non-executable metadata roles shared by runtime and editors.</summary>
public enum ShaderAttributeCategory
{
    /// <summary>Numeric value restriction.</summary>
    Constraint,
    /// <summary>Explicit assignment correction policy.</summary>
    Policy,
    /// <summary>Editor presentation only.</summary>
    Presentation,
    /// <summary>Texture compatibility requirement.</summary>
    Resource,
    /// <summary>Human-readable documentation.</summary>
    Documentation
}
