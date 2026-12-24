namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public sealed record RuneGraphNode(
    string Id,
    string Label,
    RuneGraphNodeKind Kind,
    string? Document = null,
    int? Offset = null,
    int? Length = null
);