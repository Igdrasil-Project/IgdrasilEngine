using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Validated configuration; does not own mutable parameters or GPU resources.</summary>
public sealed record ResolvedScroll(string AssetIdentity, ScrollDocument Document, string InstanceType, string ShaderReference,
    IShaderDefinitionSource ShaderDefinition, IReadOnlyDictionary<string, ScrollParameter> EffectiveParameters, IReadOnlyList<string> Dependencies);
