namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public static partial class RuneGraphProjection
{
    private static RuneGraph GroupSharedDependencies(
        RuneGraph graph,
        int minDependencies)
    {
        minDependencies = Math.Max(2, minDependencies);

        var nodes = graph.Nodes.ToDictionary(
            node => node.Id,
            StringComparer.Ordinal
        );

        var imports = graph.Edges
            .Where(edge =>
                edge.Kind == RuneGraphEdgeKind.Imports &&
                nodes[edge.From].Kind == RuneGraphNodeKind.Stage &&
                nodes[edge.To].Kind == RuneGraphNodeKind.Module)
            .ToArray();

        var groups = imports
            .GroupBy(edge => edge.To)
            .Select(group => new
            {
                Module = group.Key,

                Stages = group
                    .Select(edge => edge.From)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToArray()
            })
            .Where(item => item.Stages.Length > 1)
            .GroupBy(item => string.Concat(
                item.Stages.Select(id => $"{id.Length}:{id}")))
            .Where(group => group.Count() >= minDependencies)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToArray();

        var result = Copy(graph);

        var removed = new HashSet<(string From, string To)>();

        var index = 0;

        foreach (var group in groups)
        {
            var modules = group
                .Select(item => item.Module)
                .ToArray();

            var stages = group.First().Stages;

            var groupId = result.AddNode(new(
                $"shared-dependencies:{index++}",
                $"Shared modules ({modules.Length})",
                RuneGraphNodeKind.DependencyGroup
            ));

            foreach (var stage in stages)
            {
                result.AddEdge(
                    stage,
                    groupId,
                    RuneGraphEdgeKind.Imports
                );

                foreach (var module in modules)
                    removed.Add((stage, module));
            }

            foreach (var module in modules)
            {
                result.AddEdge(
                    groupId,
                    module,
                    RuneGraphEdgeKind.Imports
                );
            }
        }

        return FilterEdges(
            result,
            edge => edge.Kind != RuneGraphEdgeKind.Imports ||
                    !removed.Contains((edge.From, edge.To))
        );
    }
}