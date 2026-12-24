namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Parsed local declarations. Does not contain inherited overrides or GPU state.</summary>
public sealed record ScrollDocument(int Version, string Name, string? Type, string? ShaderReference, string? ParentReference,
    IReadOnlyDictionary<string, ScrollValue> ParameterOverrides, IReadOnlyDictionary<string, ScrollLocation> SourceLocations);
