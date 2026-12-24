namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public sealed class RuneGraph
{
    private readonly Dictionary<string, RuneGraphNode> _nodes =
        new(StringComparer.Ordinal);

    private readonly HashSet<RuneGraphEdge> _edges = [];

    public IReadOnlyCollection<RuneGraphNode> Nodes =>
        _nodes.Values;

    public IReadOnlyCollection<RuneGraphEdge> Edges =>
        _edges;

    public string AddNode(RuneGraphNode node)
    {
        _nodes.TryAdd(node.Id, node);
        return node.Id;
    }

    public void AddEdge(
        string from,
        string to,
        RuneGraphEdgeKind kind,
        string? label = null)
    {
        _edges.Add(new RuneGraphEdge(from, to, kind, label));
    }
}