namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Actionable metadata/assignment failure retaining the responsible source attribute.</summary>
public sealed class ShaderPropertyValidationException(string property, string message, ShaderPropertyAttribute? attribute = null, int argument = -1)
    : ArgumentException($"Property '{property}': {message}")
{
    /// <summary>Responsible declarative attribute, when available.</summary>
    public ShaderPropertyAttribute? Attribute { get; } = attribute;
    /// <summary>Responsible positional argument, or -1 for the entire attribute.</summary>
    public int Argument { get; } = argument;
}
