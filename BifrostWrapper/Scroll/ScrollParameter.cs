using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Validated immutable effective value with Rune metadata and override provenance.</summary>
public sealed record ScrollParameter(ShaderPropertyDefinition Property, object Value, object RuneDefault,
    string? SourceAsset, ScrollLocation Location, bool IsLocalOverride)
{
    /// <summary>True when the value originates in an ancestor Scroll rather than Rune or this document.</summary>
    public bool IsInherited => SourceAsset is not null && !IsLocalOverride;
}
