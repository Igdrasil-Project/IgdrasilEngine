using System.Text;
using IgdrasilEngine.RuneTooling.Syntax.Graph;

namespace IgdrasilEngine.RuneTooling.Syntax;

public static partial class RuneGraphGenerator
{
    public static string ExportMermaid(
        RuneGraph graph,
        RuneGraphOptions? options = null)
    {
        options ??= new RuneGraphOptions();

        return ResolveDiagram(options) switch
        {
            RuneGraphDiagram.Class =>
                ExportClassDiagram(graph, options),

            RuneGraphDiagram.Flowchart =>
                ExportFlowchart(graph, options),

            RuneGraphDiagram.Architecture =>
                ExportArchitectureDiagram(graph, options),

            RuneGraphDiagram.Block =>
                ExportBlockDiagram(graph, options),

            RuneGraphDiagram.Sequence =>
                ExportSequenceDiagram(graph, options),

            _ => throw new NotSupportedException()
        };
    }

    private static string ExportClassDiagram(
        RuneGraph graph,
        RuneGraphOptions options)
    {
        var builder = new StringBuilder();

        builder.AppendLine("classDiagram");

        builder.AppendLine(
            $"    direction {GetDirection(options.Direction)}");

        var nodes = graph.Nodes
            .OrderBy(node => node.Id, StringComparer.Ordinal)
            .ToArray();

        var ids = CreateAliases(graph);

        var nodeMap = nodes.ToDictionary(
            node => node.Id,
            StringComparer.Ordinal
        );

        var members = new Dictionary<string, List<RuneGraphNode>>(
            StringComparer.Ordinal
        );

        var collapsed = new HashSet<string>(
            StringComparer.Ordinal
        );

        foreach (var edge in graph.Edges)
        {
            if (edge.Kind != RuneGraphEdgeKind.Contains)
                continue;

            var node = nodeMap[edge.To];

            var collapse = node.Kind switch
            {
                RuneGraphNodeKind.Property =>
                    options.Projection.CollapseProperties,

                RuneGraphNodeKind.InstanceProperty =>
                    options.Projection.CollapseInstanceProperties,

                _ => false
            };

            if (!collapse)
                continue;

            if (!members.TryGetValue(edge.From, out var fields))
            {
                fields = [];
                members.Add(edge.From, fields);
            }

            fields.Add(node);
            collapsed.Add(node.Id);
        }

        foreach (var node in nodes)
        {
            if (collapsed.Contains(node.Id))
                continue;

            var id = ids[node.Id];
            var label = GetLabel(node, options);

            builder.AppendLine(
                $"    class {id}[\"{label}\"] {{");

            builder.AppendLine(
                $"        <<{node.Kind}>>");

            if (members.TryGetValue(node.Id, out var fields))
            {
                foreach (var field in fields
                             .OrderBy(f => f.Label, StringComparer.Ordinal))
                {
                    builder.AppendLine(
                        $"        {EscapeMermaid(field.Label)}");
                }
            }

            builder.AppendLine("    }");
        }

        builder.AppendLine();

        foreach (var edge in graph.Edges
                     .OrderBy(e => e.From, StringComparer.Ordinal)
                     .ThenBy(e => e.To, StringComparer.Ordinal)
                     .ThenBy(e => e.Kind))
        {
            if (collapsed.Contains(edge.From) ||
                collapsed.Contains(edge.To))
            {
                continue;
            }

            var relation = edge.Kind switch
            {
                RuneGraphEdgeKind.Extends => "--|>",
                RuneGraphEdgeKind.Implements => "..|>",
                RuneGraphEdgeKind.Contains => "*--",
                RuneGraphEdgeKind.Imports => "..>",
                RuneGraphEdgeKind.Requires => "..>",
                RuneGraphEdgeKind.DeclaredIn => "..>",
                RuneGraphEdgeKind.Binds => "-->",
                RuneGraphEdgeKind.Dispatches => "-->",
                _ => "..>"
            };

            var label = options.Projection.HideEdgeLabels
                ? ""
                : $" : {EscapeMermaid(edge.Label ?? edge.Kind.ToString())}";

            builder.AppendLine(
                $"    {ids[edge.From]} {relation} {ids[edge.To]}{label}");
        }

        return builder.ToString();
    }

    private static string ShortName(string name)
    {
        var index = name.LastIndexOf("::", StringComparison.Ordinal);

        if (index >= 0)
            return name[(index + 2)..];

        index = name.LastIndexOf('/');

        return index >= 0 ? name[(index + 1)..] : name;
    }

    private static string GetDirection(RuneGraphDirection direction)
    {
        return direction switch
        {
            RuneGraphDirection.LeftToRight => "LR",
            RuneGraphDirection.RightToLeft => "RL",
            RuneGraphDirection.TopToBottom => "TB",
            RuneGraphDirection.BottomToTop => "BT",
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };
    }private static Dictionary<string, string> CreateAliases(RuneGraph graph)
    {
        return graph.Nodes
            .OrderBy(node => node.Id, StringComparer.Ordinal)
            .Select((node, index) => (node.Id, Alias: $"N{index}"))
            .ToDictionary(
                item => item.Id,
                item => item.Alias,
                StringComparer.Ordinal
            );
    }private static string ExportFlowchart(
        RuneGraph graph,
        RuneGraphOptions options)
    {
        var builder = new StringBuilder();
        var ids = CreateAliases(graph);

        builder.AppendLine(
            $"flowchart {GetDirection(options.Direction)}");

        foreach (var node in graph.Nodes
                     .OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            var id = ids[node.Id];
            var label = GetLabel(node, options);

            var declaration = node.Kind switch
            {
                RuneGraphNodeKind.Pass =>
                    $"{id}(\"{label}\")",

                RuneGraphNodeKind.RenderTarget =>
                    $"{id}[(\"{label}\")]",

                RuneGraphNodeKind.InstanceSchema =>
                    $"{id}[(\"{label}\")]",

                RuneGraphNodeKind.Dispatcher =>
                    $"{id}{{\"{label}\"}}",

                RuneGraphNodeKind.AbstractShader =>
                    $"{id}[[\"{label}\"]]",

                _ => $"{id}[\"{label}\"]"
            };

            builder.AppendLine($"    {declaration}");
            builder.AppendLine($"    class {id} kind{node.Kind}");
        }

        foreach (var edge in graph.Edges)
        {
            var from = ids[edge.From];
            var to = ids[edge.To];

            var arrow = edge.Kind switch
            {
                RuneGraphEdgeKind.Extends => "==>",
                RuneGraphEdgeKind.Implements => "-.->",
                RuneGraphEdgeKind.DeclaredIn => "-.->",
                RuneGraphEdgeKind.RelativeTo => "-.->",
                _ => "-->"
            };

            var label = EscapeMermaid(
                edge.Label ?? edge.Kind.ToString());

            builder.AppendLine(
                $"    {from} {arrow}|\"{label}\"| {to}");
        }

        foreach (var kind in Enum.GetValues<RuneGraphNodeKind>())
            builder.AppendLine(
                $"    classDef kind{kind} {GetNodeStyle(kind)}");

        return builder.ToString();
    }private static string GetNodeStyle(RuneGraphNodeKind kind)
    {
        return kind switch
        {
            RuneGraphNodeKind.Shader =>
                "fill:#312e81,stroke:#818cf8,color:#fff",

            RuneGraphNodeKind.AbstractShader =>
                "fill:#3b0764,stroke:#a78bfa,color:#fff",

            RuneGraphNodeKind.Module =>
                "fill:#164e63,stroke:#22d3ee,color:#fff",

            RuneGraphNodeKind.Interface =>
                "fill:#4c1d95,stroke:#c084fc,color:#fff",

            RuneGraphNodeKind.Implementation =>
                "fill:#14532d,stroke:#4ade80,color:#fff",

            RuneGraphNodeKind.Contract =>
                "fill:#581c87,stroke:#d8b4fe,color:#fff",

            RuneGraphNodeKind.Dispatcher =>
                "fill:#713f12,stroke:#facc15,color:#fff",

            RuneGraphNodeKind.Pass =>
                "fill:#1e3a8a,stroke:#60a5fa,color:#fff",

            RuneGraphNodeKind.Stage =>
                "fill:#172554,stroke:#93c5fd,color:#fff",

            RuneGraphNodeKind.RenderTarget =>
                "fill:#134e4a,stroke:#2dd4bf,color:#fff",

            RuneGraphNodeKind.InstanceSchema =>
                "fill:#831843,stroke:#f472b6,color:#fff",

            RuneGraphNodeKind.Unresolved =>
                "fill:#7f1d1d,stroke:#f87171,color:#fff",
            RuneGraphNodeKind.Namespace =>
                "fill:#312e81,stroke:#a78bfa,color:#fff",

            RuneGraphNodeKind.DependencyGroup =>
                "fill:#164e63,stroke:#67e8f9,color:#fff",
            _ =>
                "fill:#27272a,stroke:#71717a,color:#fff"
        };
    }

    private static string ExportArchitectureDiagram(
        RuneGraph graph,
        RuneGraphOptions options)
    {
        var builder = new StringBuilder();
        var ids = CreateAliases(graph);

        builder.AppendLine(
            $"flowchart {GetDirection(options.Direction)}");

        var grouped = new HashSet<string>(
            StringComparer.Ordinal
        );

        void WriteNode(RuneGraphNode node)
        {
            builder.AppendLine(
                $"    {ids[node.Id]}[\"{GetLabel(node, options)}\"]");

            builder.AppendLine(
                $"    class {ids[node.Id]} kind{node.Kind}");
        }

        if (options.Projection.GroupNamespaces)
        {
            var groups = graph.Nodes
                .Select(node => new
                {
                    Node = node,

                    Namespace = RuneGraphProjection.GetNamespace(
                        node,
                        options.Projection.NamespaceDepth
                    )
                })
                .Where(item => item.Namespace is not null)
                .GroupBy(item => item.Namespace!)
                .OrderBy(group => group.Key, StringComparer.Ordinal);

            var index = 0;

            foreach (var group in groups)
            {
                builder.AppendLine(
                    $"    subgraph G{index++}[\"{EscapeMermaid(group.Key)}\"]");

                foreach (var item in group)
                {
                    WriteNode(item.Node);
                    grouped.Add(item.Node.Id);
                }

                builder.AppendLine("    end");
            }
        }

        foreach (var node in graph.Nodes)
        {
            if (!grouped.Contains(node.Id))
                WriteNode(node);
        }

        foreach (var edge in graph.Edges)
        {
            var arrow = edge.Kind switch
            {
                RuneGraphEdgeKind.Extends => "==>",
                RuneGraphEdgeKind.Implements => "-.->",
                _ => "-->"
            };

            var label = options.Projection.HideEdgeLabels
                ? ""
                : $"|\"{EscapeMermaid(edge.Label ?? edge.Kind.ToString())}\"|";

            builder.AppendLine(
                $"    {ids[edge.From]} {arrow}{label} {ids[edge.To]}");
        }

        foreach (var kind in Enum.GetValues<RuneGraphNodeKind>())
        {
            builder.AppendLine(
                $"    classDef kind{kind} {GetNodeStyle(kind)}");
        }

        return builder.ToString();
    }
    private static string ExportBlockDiagram(
        RuneGraph graph,
        RuneGraphOptions options)
    {
        var builder = new StringBuilder();
        var ids = CreateAliases(graph);

        builder.AppendLine("block-beta");

        var columns = Math.Max(
            1,
            (int)Math.Ceiling(Math.Sqrt(graph.Nodes.Count()))
        );

        builder.AppendLine($"    columns {columns}");

        foreach (var node in graph.Nodes
                     .OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            var id = ids[node.Id];
            var label = GetLabel(node, options);

            builder.AppendLine($"    {id}[\"{label}\"]");
        }

        foreach (var edge in graph.Edges)
        {
            var from = ids[edge.From];
            var to = ids[edge.To];

            var label = EscapeMermaid(
                edge.Label ?? edge.Kind.ToString());

            builder.AppendLine(
                $"    {from} -- \"{label}\" --> {to}");
        }

        foreach (var node in graph.Nodes)
        {
            builder.AppendLine(
                $"    style {ids[node.Id]} {GetNodeStyle(node.Kind)}");
        }

        return builder.ToString();
    }private static string ExportSequenceDiagram(
        RuneGraph graph,
        RuneGraphOptions options)
    {
        var builder = new StringBuilder();
        var ids = CreateAliases(graph);

        var passes = graph.Nodes
            .Where(n => n.Kind == RuneGraphNodeKind.Pass)
            .OrderBy(n => n.Id, StringComparer.Ordinal)
            .ToArray();

        var resources = graph.Nodes
            .Where(n => n.Kind == RuneGraphNodeKind.RenderTarget)
            .OrderBy(n => n.Id, StringComparer.Ordinal)
            .ToArray();

        builder.AppendLine("sequenceDiagram");
        builder.AppendLine("    participant GPU as Render Pipeline");

        foreach (var node in passes.Concat(resources))
        {
            builder.AppendLine(
                $"    participant {ids[node.Id]} as {GetLabel(node, options)}");
        }

        var ordered = SortPasses(graph);

        foreach (var pass in ordered)
        {
            var id = ids[pass.Id];

            builder.AppendLine($"    GPU->>{id}: Execute");
            builder.AppendLine($"    activate {id}");

            foreach (var edge in graph.Edges.Where(e =>
                         e.To == pass.Id &&
                         e.Kind == RuneGraphEdgeKind.Reads))
            {
                var resource = ids[edge.From];
                var label = EscapeMermaid(edge.Label ?? "Read");

                builder.AppendLine(
                    $"    {id}->>{resource}: {label}");

                builder.AppendLine(
                    $"    {resource}-->>{id}: Data");
            }

            foreach (var edge in graph.Edges.Where(e =>
                         e.From == pass.Id &&
                         e.Kind == RuneGraphEdgeKind.Writes))
            {
                var resource = ids[edge.To];
                var label = EscapeMermaid(edge.Label ?? "Write");

                builder.AppendLine(
                    $"    {id}->>{resource}: {label}");
            }

            builder.AppendLine($"    deactivate {id}");
        }

        return builder.ToString();
    }private static IReadOnlyList<RuneGraphNode> SortPasses(
        RuneGraph graph)
    {
        var passes = graph.Nodes
            .Where(n => n.Kind == RuneGraphNodeKind.Pass)
            .ToDictionary(n => n.Id, StringComparer.Ordinal);

        var dependencies = passes.Keys.ToDictionary(
            id => id,
            _ => new HashSet<string>(StringComparer.Ordinal),
            StringComparer.Ordinal
        );

        foreach (var edge in graph.Edges)
        {
            if (edge.Kind != RuneGraphEdgeKind.ExecutesAfter)
                continue;

            if (passes.ContainsKey(edge.From) &&
                passes.ContainsKey(edge.To))
            {
                dependencies[edge.From].Add(edge.To);
            }
        }

        var ready = new SortedSet<string>(
            dependencies
                .Where(item => item.Value.Count == 0)
                .Select(item => item.Key),
            StringComparer.Ordinal
        );

        var result = new List<RuneGraphNode>();

        while (ready.Count > 0)
        {
            var id = ready.Min!;
            ready.Remove(id);

            result.Add(passes[id]);

            foreach (var (owner, requirements) in dependencies)
            {
                if (requirements.Remove(id) &&
                    requirements.Count == 0)
                {
                    ready.Add(owner);
                }
            }
        }

        if (result.Count != passes.Count)
            throw new InvalidOperationException(
                "Cyclic render pass dependencies.");

        return result;
    }

    private static string GetLabel(
        RuneGraphNode node,
        RuneGraphOptions options)
    {
        var label = options.QualifiedNames
            ? node.Label
            : ShortName(node.Label);

        return EscapeMermaid(label);
    }

    private static string EscapeMermaid(string text)
    {
        return text
            .Replace("#", "#35;")
            .Replace("&", "#38;")
            .Replace("\"", "#34;")
            .Replace("<", "#60;")
            .Replace(">", "#62;")
            .Replace("|", "#124;")
            .Replace("\r", "")
            .Replace("\n", " ");
    }
}