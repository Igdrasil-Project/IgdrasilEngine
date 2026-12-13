using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Routes one target attachment into an existing typed texture property. Optional inputs bind zero and report availability in a Bool property.</summary>
public sealed record ShaderAttachmentInput
{
    /// <summary>Optional independently cached sampled view.</summary>
    [SerializableField] public ForgeSamplerOptions? Sampler { get; init; }
    /// <summary>Texture2D or UIntTexture2D property name.</summary>
    [SerializableField] public string Property { get; init; } = "";
    /// <summary>Declared target name.</summary>
    [SerializableField] public string Target { get; init; } = "";
    /// <summary>Attachment name, or decimal zero-based index.</summary>
    [SerializableField] public string Attachment { get; init; } = "0";
    /// <summary>Optional Bool property; false selects a typed zero fallback. Null makes the input required.</summary>
    [SerializableField] public string? Availability { get; init; }
}
