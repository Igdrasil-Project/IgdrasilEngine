namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Tokens plus recoverable delimiter diagnostics; embedded Slang is opaque to Rune lexing.</summary>
public sealed record RuneLexicalResult(IReadOnlyList<RuneToken> Tokens, IReadOnlyList<RuneDiagnostic> Diagnostics);
