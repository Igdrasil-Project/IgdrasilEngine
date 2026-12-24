namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public static partial class RuneGraphProjection
{
    public static RuneGraph Apply(
        RuneGraph source,
        RuneGraphProjectionOptions options)
    {
        var graph = Copy(source);

        if (options.MaxDepth is { } depth)
        {
            if (depth < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(options.MaxDepth));

            graph = LimitDepth(graph, options.RootId, depth);
        }

        if (options.HideSourceNodes)
        {
            graph = FilterNodes(
                graph,
                node => node.Kind != RuneGraphNodeKind.ExternalSource
            );
        }

        if (options.TransitiveReduction)
            graph = ReduceImports(graph);

        if (options.GroupSharedDependencies)
        {
            graph = GroupSharedDependencies(
                graph,
                options.MinSharedDependencies
            );
        }

        if (options.CollapseNamespaces)
        {
            graph = CollapseNamespaces(
                graph,
                options.NamespaceDepth
            );
        }

        if (options.HideContainment)
        {
            graph = FilterEdges(
                graph,
                edge => edge.Kind != RuneGraphEdgeKind.Contains
            );

            graph = RemoveIsolatedNodes(graph, options.RootId);
        }

        return graph;
    }

    private static RuneGraph Copy(RuneGraph source)
    {
        return Create(source.Nodes, source.Edges);
    }

    private static RuneGraph Create(
        IEnumerable<RuneGraphNode> nodes,
        IEnumerable<RuneGraphEdge> edges)
    {
        var graph = new RuneGraph();

        foreach (var node in nodes)
            graph.AddNode(node);

        foreach (var edge in edges)
        {
            graph.AddEdge(
                edge.From,
                edge.To,
                edge.Kind,
                edge.Label
            );
        }

        return graph;
    }

    private static RuneGraph FilterNodes(
        RuneGraph graph,
        Func<RuneGraphNode, bool> predicate)
    {
        var nodes = graph.Nodes.Where(predicate).ToArray();

        var ids = nodes
            .Select(node => node.Id)
            .ToHashSet(StringComparer.Ordinal);

        return Create(
            nodes,
            graph.Edges.Where(edge =>
                ids.Contains(edge.From) &&
                ids.Contains(edge.To))
        );
    }

    private static RuneGraph FilterEdges(
        RuneGraph graph,
        Func<RuneGraphEdge, bool> predicate)
    {
        return Create(
            graph.Nodes,
            graph.Edges.Where(predicate)
        );
    }

    private static RuneGraph RemoveIsolatedNodes(
        RuneGraph graph,
        string? rootId)
    {
        var connected = graph.Edges
            .SelectMany(edge => new[] { edge.From, edge.To })
            .ToHashSet(StringComparer.Ordinal);

        return FilterNodes(
            graph,
            node => connected.Contains(node.Id) ||
                    node.Id == rootId
        );
    }
}