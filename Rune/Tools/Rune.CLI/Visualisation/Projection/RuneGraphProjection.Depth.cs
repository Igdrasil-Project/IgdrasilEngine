namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public static partial class RuneGraphProjection
{
    private static RuneGraph LimitDepth(
        RuneGraph graph,
        string? rootId,
        int maxDepth)
    {
        if (rootId is null)
        {
            throw new ArgumentException(
                "RootId is required for depth projection.");
        }

        if (!graph.Nodes.Any(node => node.Id == rootId))
        {
            throw new ArgumentException(
                $"Graph root '{rootId}' was not found.");
        }

        var adjacency = graph.Edges
            .ToLookup(edge => edge.From);

        var distances = new Dictionary<string, int>(
            StringComparer.Ordinal
        )
        {
            [rootId] = 0
        };

        var queue = new Queue<string>();
        queue.Enqueue(rootId);

        while (queue.TryDequeue(out var current))
        {
            var depth = distances[current];

            if (depth >= maxDepth)
                continue;

            foreach (var edge in adjacency[current])
            {
                if (!distances.TryAdd(edge.To, depth + 1))
                    continue;

                queue.Enqueue(edge.To);
            }
        }

        return FilterNodes(
            graph,
            node => distances.ContainsKey(node.Id)
        );
    }
}