namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public sealed record RuneGraphEdge(
    string From,
    string To,
    RuneGraphEdgeKind Kind,
    string? Label = null
);