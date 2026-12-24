namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>A replacement in an immutable UTF-16 document snapshot.</summary>
public sealed record RuneTextEdit(RuneRange Range, string NewText);
