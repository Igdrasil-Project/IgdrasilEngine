namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Lossless token offsets in the original UTF-16 document.</summary>
public sealed record RuneToken(RuneTokenKind Kind, int Offset, int Length, string Text);
