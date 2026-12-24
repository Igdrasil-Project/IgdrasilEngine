namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Half-open source range with zero-based UTF-16 positions.</summary>
public readonly record struct RuneRange(RunePosition Start, RunePosition End);
