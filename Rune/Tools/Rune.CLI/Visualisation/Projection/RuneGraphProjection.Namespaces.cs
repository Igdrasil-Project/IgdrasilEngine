namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public static partial class RuneGraphProjection
{
    public static string? GetNamespace(
        RuneGraphNode node,
        int depth = 1)
    {
        if (node.Kind != RuneGraphNodeKind.Module)
            return null;

        var parts = node.Label
            .Replace("::", "/")
            .Replace('\\', '/')
            .Split(
                '/',
                StringSplitOptions.RemoveEmptyEntries
            );

        if (parts.Length < 2)
            return null;

        return string.Join(
            "::",
            parts.Take(
                Math.Clamp(depth, 1, parts.Length - 1)
            )
        );
    }

    private static RuneGraph CollapseNamespaces(
        RuneGraph graph,
        int depth)
    {
        var result = new RuneGraph();

        var mapping = new Dictionary<string, string>(
            StringComparer.Ordinal
        );

        var groups = graph.Nodes
            .Where(node => GetNamespace(node, depth) is not null)
            .GroupBy(node => GetNamespace(node, depth)!);

        foreach (var group in groups)
        {
            var members = group.ToArray();

            var id = result.AddNode(new(
                $"namespace:{group.Key}",
                $"{group.Key} ({members.Length} modules)",
                RuneGraphNodeKind.Namespace
            ));

            foreach (var member in members)
                mapping[member.Id] = id;
        }

        foreach (var node in graph.Nodes)
        {
            if (mapping.ContainsKey(node.Id))
                continue;

            mapping[node.Id] = result.AddNode(node);
        }

        var edges = graph.Edges
            .Select(edge => new
            {
                From = mapping[edge.From],
                To = mapping[edge.To],
                edge.Kind,
                edge.Label
            })
            .Where(edge => edge.From != edge.To)
            .GroupBy(edge => new
            {
                edge.From,
                edge.To,
                edge.Kind
            });

        foreach (var group in edges)
        {
            var labels = group
                .Select(edge => edge.Label)
                .Where(label => label is not null)
                .Distinct()
                .ToArray();

            var count = group.Count();

            var label = count > 1
                ? $"{group.Key.Kind} ×{count}"
                : labels.FirstOrDefault();

            result.AddEdge(
                group.Key.From,
                group.Key.To,
                group.Key.Kind,
                label
            );
        }

        return result;
    }
}