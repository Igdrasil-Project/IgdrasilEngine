namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Unconverted scalar or flat sequence. Its final type comes exclusively from Rune.</summary>
public sealed record ScrollValue(string? Scalar, IReadOnlyList<string>? Sequence, ScrollLocation Location, ScrollLocation NameLocation, bool IsQuoted = false);
