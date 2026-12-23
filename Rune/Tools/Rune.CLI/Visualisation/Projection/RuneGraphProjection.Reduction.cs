namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public static partial class RuneGraphProjection
{
    private static RuneGraph ReduceImports(RuneGraph graph)
    {
        var imports = graph.Edges
            .Where(edge => edge.Kind == RuneGraphEdgeKind.Imports)
            .OrderBy(edge => edge.From, StringComparer.Ordinal)
            .ThenBy(edge => edge.To, StringComparer.Ordinal)
            .ToArray();

        var adjacency = new Dictionary<string, HashSet<string>>(
            StringComparer.Ordinal
        );

        foreach (var edge in imports)
        {
            if (!adjacency.TryGetValue(edge.From, out var targets))
            {
                targets = new HashSet<string>(StringComparer.Ordinal);
                adjacency.Add(edge.From, targets);
            }

            targets.Add(edge.To);
        }

        // Do not simplify cyclic import graphs.
        if (ContainsCycle(adjacency))
            return graph;

        var removed = new HashSet<(string From, string To)>();

        foreach (var edge in imports)
        {
            var targets = adjacency[edge.From];

            if (!targets.Remove(edge.To))
                continue;

            if (Reachable(adjacency, edge.From, edge.To))
            {
                removed.Add((edge.From, edge.To));
            }
            else
            {
                targets.Add(edge.To);
            }
        }

        return FilterEdges(
            graph,
            edge => edge.Kind != RuneGraphEdgeKind.Imports ||
                    !removed.Contains((edge.From, edge.To))
        );
    }

    private static bool Reachable(
        Dictionary<string, HashSet<string>> adjacency,
        string from,
        string to)
    {
        var visited = new HashSet<string>(
            StringComparer.Ordinal
        );

        var stack = new Stack<string>();
        stack.Push(from);

        while (stack.TryPop(out var current))
        {
            if (!visited.Add(current))
                continue;

            if (current == to)
                return true;

            if (!adjacency.TryGetValue(current, out var targets))
                continue;

            foreach (var target in targets)
                stack.Push(target);
        }

        return false;
    }

    private static bool ContainsCycle(
        Dictionary<string, HashSet<string>> adjacency)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);

        bool Visit(string node)
        {
            if (active.Contains(node))
                return true;

            if (!visited.Add(node))
                return false;

            active.Add(node);

            if (adjacency.TryGetValue(node, out var targets))
            {
                foreach (var target in targets)
                {
                    if (Visit(target))
                        return true;
                }
            }

            active.Remove(node);
            return false;
        }

        return adjacency.Keys.Any(Visit);
    }
}