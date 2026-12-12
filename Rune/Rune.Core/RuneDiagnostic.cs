namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Structured syntax, semantic or backend diagnostic. Generated errors remain identifiable.</summary>
public sealed record RuneDiagnostic(string Code, RuneDiagnosticSeverity Severity, string Message, string Document, RuneRange Range)
{
    public IReadOnlyList<RuneRelatedLocation> Related { get; init; } = [];
    public bool IsGenerated { get; init; }
}
