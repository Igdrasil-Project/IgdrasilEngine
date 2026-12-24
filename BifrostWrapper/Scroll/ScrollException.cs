namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Configuration failure retaining structured original-source diagnostics.</summary>
public sealed class ScrollException(IReadOnlyList<ScrollDiagnostic> diagnostics)
    : Exception(string.Join(Environment.NewLine, diagnostics.Select(d => $"{d.Location.Document}({d.Location.Line + 1},{d.Location.Column + 1}): {d.Code}: {d.Message}")))
{
    /// <summary>Original diagnostics.</summary>
    public IReadOnlyList<ScrollDiagnostic> Diagnostics { get; } = diagnostics;
}
