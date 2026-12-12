namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Zero-based line and UTF-16 character offset, matching LSP.</summary>
public readonly record struct RunePosition(int Line, int Character);
