using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using IgdrasilEngine.RuneTooling.Syntax.Graph;
using SynLex.SyntacticAnalysis;

namespace IgdrasilEngine.RuneTooling.Syntax;

public static partial class RuneGraphGenerator
{
    public static void Generate(string[] args)
    {
        if (args.Length < 2)
            throw new ArgumentException("Expected a Rune file.");

        var file = Path.GetFullPath(args[1]);
        var options = ParseOptions(args);

        var syntax = RuneEditorSnapshot.Create(
            new RuneSourceText(
                new Uri(file).AbsoluteUri,
                File.ReadAllText(file)
            )
        );

        var graph = Build(syntax, options);

        var rootId = syntax.Analysis.Semantic.Root is { } root
            ? $"document:{root.Path}"
            : null;

        graph = RuneGraphProjection.Apply(
            graph,
            options.Projection with
            {
                RootId = rootId
            }
        );

        var mermaid = ExportMermaid(graph, options);

        var output = GetArgument(args, "--output");

        if (output is not null)
            File.WriteAllText(output, mermaid);
        else
            Console.WriteLine(mermaid);
    }

    private static RuneGraphOptions ParseOptions(string[] args)
    {
        return new RuneGraphOptions
        {
            Sections = ParseEnum(
                args, "--sections",
                RuneGraphSections.Architecture),

            Diagram = ParseEnum(
                args, "--diagram",
                RuneGraphDiagram.Auto),

            Direction = ParseEnum(
                args, "--direction",
                RuneGraphDirection.TopToBottom),

            View = ParseEnum(
                args, "--view",
                RuneGraphView.Resolved),

            QualifiedNames = !args.Contains("--short-names"),

            IncludeGenerated = !args.Contains("--hide-generated"),

            IncludeUnresolved = !args.Contains("--hide-unresolved"),
            Projection = new RuneGraphProjectionOptions
            {
                CollapseProperties =
                    !args.Contains("--expand-properties"),

                CollapseInstanceProperties =
                    !args.Contains("--expand-instance-properties"),

                GroupSharedDependencies =
                    args.Contains("--group-shared-dependencies"),

                GroupNamespaces =
                    args.Contains("--group-namespaces"),

                CollapseNamespaces =
                    args.Contains("--collapse-namespaces"),

                HideSourceNodes =
                    args.Contains("--hide-sources"),

                HideContainment =
                    args.Contains("--hide-containment"),

                HideEdgeLabels =
                    args.Contains("--hide-edge-labels"),

                TransitiveReduction =
                    args.Contains("--transitive-reduction"),

                MaxDepth = ParseIntArgument(args, "--depth"),

                NamespaceDepth =
                    ParseIntArgument(args, "--namespace-depth") ?? 1,

                MinSharedDependencies =
                    ParseIntArgument(args, "--min-shared-dependencies") ?? 3
            }
        };
    }
    
    private static int? ParseIntArgument(
        string[] args,
        string name)
    {
        var value = GetArgument(args, name);

        if (value is null)
            return null;

        if (!int.TryParse(value, out var result))
        {
            throw new ArgumentException(
                $"Invalid integer '{value}' for {name}.");
        }

        return result;
    }

    private static T ParseEnum<T>(
        string[] args,
        string argument,
        T defaultValue)
        where T : struct, Enum
    {
        var value = GetArgument(args, argument);

        if (value is null)
            return defaultValue;

        if (!Enum.TryParse<T>(value, true, out var result))
            throw new ArgumentException(
                $"Invalid value '{value}' for {argument}.");

        return result;
    }

    private static string? GetArgument(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);

        if (index < 0)
            return null;

        return index + 1 >= args.Length
            ? throw new ArgumentException($"Missing value for {name}.")
            : args[index + 1];
    }

    private static RuneGraphDiagram ResolveDiagram(
        RuneGraphOptions options)
    {
        if (options.Diagram != RuneGraphDiagram.Auto)
            return options.Diagram;

        var sections = options.Sections;

        const RuneGraphSections execution =
            RuneGraphSections.Pipeline |
            RuneGraphSections.Resources |
            RuneGraphSections.Stages;

        const RuneGraphSections structural =
            RuneGraphSections.Inheritance |
            RuneGraphSections.Contracts |
            RuneGraphSections.Properties |
            RuneGraphSections.Instances;

        if ((sections & execution) != 0)
            return RuneGraphDiagram.Flowchart;

        if ((sections & structural) != 0)
            return RuneGraphDiagram.Class;

        if (sections == RuneGraphSections.Dependencies)
            return RuneGraphDiagram.Architecture;

        return RuneGraphDiagram.Flowchart;
    }

    public static RuneGraph Build(
        RuneEditorSnapshot syntax,
        RuneGraphOptions? options = null)
    {
        options ??= new RuneGraphOptions();

        var graph = new RuneGraph();

        var semantic = syntax.Analysis.Semantic;
        var linked = syntax.Analysis.Linked;

        bool Enabled(RuneGraphSections section)
            => (options.Sections & section) != 0;

        if (Enabled(RuneGraphSections.Dependencies))
            CollectDependencies(graph, semantic);

        if (semantic.Root is not { } root)
            return graph;

        var shaderId = graph.AddNode(new(
            $"document:{root.Path}",
            root.Name,
            root.IsModule
                ? RuneGraphNodeKind.Module
                : root.IsAbstract
                    ? RuneGraphNodeKind.AbstractShader
                    : RuneGraphNodeKind.Shader,
            root.Path,
            root.Syntax.Token.Offset,
            root.Syntax.Token.Length
        ));

        if (Enabled(RuneGraphSections.Inheritance))
            CollectInheritance(graph, semantic);

        if (Enabled(RuneGraphSections.Contracts))
            CollectContracts(graph, linked, shaderId);

        if (Enabled(RuneGraphSections.Properties))
            CollectProperties(graph, linked, shaderId);

        if (Enabled(RuneGraphSections.Instances))
            CollectInstanceSchemas(graph, linked, shaderId);

        if (Enabled(RuneGraphSections.Stages))
            CollectStages(graph, linked, shaderId);

        if (syntax.Definition is { } definition)
        {
            if (Enabled(RuneGraphSections.Pipeline))
                CollectPipeline(graph, definition, shaderId);

            if (Enabled(RuneGraphSections.Resources))
                CollectResources(graph, definition, shaderId);
        }

        return graph;
    }

    private static string GetPassId(
        string shaderId,
        string? name,
        int index = 0)
    {
        return string.IsNullOrEmpty(name)
            ? $"{shaderId}:pass:unnamed:{index}"
            : $"{shaderId}:pass:named:{name}";
    }

    private static void CollectContracts(
        RuneGraph graph,
        RuneLinkedProgram linked,
        string shaderId)
    {
        foreach (var contract in linked.Contracts)
        {
            var contractId = graph.AddNode(new(
                $"{shaderId}:contract:{contract.Alias}",
                contract.Alias,
                RuneGraphNodeKind.Contract,
                contract.Requirement.Path,
                contract.Requirement.Syntax.Token.Offset,
                contract.Requirement.Syntax.Token.Length
            ));

            var interfaceId = graph.AddNode(new(
                $"interface:{contract.Interface}",
                contract.Interface,
                RuneGraphNodeKind.Interface
            ));

            graph.AddEdge(
                shaderId,
                contractId,
                RuneGraphEdgeKind.Requires
            );

            graph.AddEdge(
                contractId,
                interfaceId,
                RuneGraphEdgeKind.Requires
            );

            string? dispatcherId = null;

            if (contract.Dispatch is { } dispatch)
            {
                dispatcherId = graph.AddNode(new(
                    $"{contractId}:dispatch",
                    $"{contract.Alias} Dispatch",
                    RuneGraphNodeKind.Dispatcher,
                    dispatch.Path,
                    dispatch.Syntax.Token.Offset,
                    dispatch.Syntax.Token.Length
                ));

                graph.AddEdge(
                    contractId,
                    dispatcherId,
                    RuneGraphEdgeKind.Contains
                );
            }

            foreach (var implementation in linked.Implementations
                         .Where(i => i.Alias == contract.Alias))
            {
                var implementationId = graph.AddNode(new(
                    $"implementation:{implementation.Type}",
                    implementation.Type,
                    RuneGraphNodeKind.Implementation
                ));

                graph.AddEdge(
                    implementationId,
                    interfaceId,
                    RuneGraphEdgeKind.Implements
                );

                graph.AddEdge(
                    dispatcherId ?? contractId,
                    implementationId,
                    dispatcherId is null
                        ? RuneGraphEdgeKind.Binds
                        : RuneGraphEdgeKind.Dispatches,
                    dispatcherId is null
                        ? null
                        : $"ID = {implementation.Id}"
                );
            }
        }
    }

    private static void CollectPipeline(
        RuneGraph graph,
        RuneShaderDefinition definition,
        string shaderId)
    {
        var passes = definition.Passes;

        for (var index = 0; index < passes.Count; index++)
        {
            var pass = passes[index];

            var passId = graph.AddNode(new(
                GetPassId(shaderId, pass.Name, index),
                string.IsNullOrEmpty(pass.Name)
                    ? $"Pass {index}"
                    : pass.Name,
                RuneGraphNodeKind.Pass
            ));

            graph.AddEdge(
                shaderId,
                passId,
                RuneGraphEdgeKind.Contains
            );
        }

        for (var index = 0; index < passes.Count; index++)
        {
            var pass = passes[index];

            if (pass.Execution?.After is not { } after)
                continue;

            var passId = GetPassId(
                shaderId, pass.Name, index);

            for (var dependency = 0;
                 dependency < passes.Count;
                 dependency++)
            {
                var previous = passes[dependency];

                if (previous.Name != after)
                    continue;

                graph.AddEdge(
                    passId,
                    GetPassId(
                        shaderId,
                        previous.Name,
                        dependency
                    ),
                    RuneGraphEdgeKind.ExecutesAfter
                );
            }
        }
    }

    private static void CollectDependencies(
        RuneGraph graph,
        RuneSemanticResult semantic)
    {
        var comparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var documents = semantic.Dependencies.ToDictionary(
            d => d.Path, comparer);

        if (semantic.Root is { } root)
            documents[root.Path] = root;

        string DocumentId(RuneSemanticDocument document)
            => $"document:{document.Path}";

        foreach (var document in documents.Values)
        {
            graph.AddNode(new(
                DocumentId(document),
                document.Name,
                document.IsModule
                    ? RuneGraphNodeKind.Module
                    : document.IsAbstract
                        ? RuneGraphNodeKind.AbstractShader
                        : RuneGraphNodeKind.Shader,
                document.Path,
                document.Syntax.Token.Offset,
                document.Syntax.Token.Length
            ));
        }

        foreach (var document in documents.Values)
            Visit(document, document.Syntax, DocumentId(document));

        void Visit(
            RuneSemanticDocument document,
            AbstractSyntaxTree node,
            string ownerId)
        {
            foreach (var child in node.Branches)
            {
                var kind = (RuneSyntaxKind)child.Token.Type;

                switch (kind)
                {
                    case RuneSyntaxKind.Import:
                    case RuneSyntaxKind.Extends:
                    {
                        var reference = child.Branches
                            .ElementAtOrDefault(1)?
                            .Token.Content.Trim('"');

                        if (string.IsNullOrEmpty(reference))
                            break;

                        string? path = null;

                        try
                        {
                            path = Path.GetFullPath(
                                reference.Replace(
                                    '\\', Path.DirectorySeparatorChar),
                                Path.GetDirectoryName(document.Path)!
                            );
                        }
                        catch (Exception ex) when (
                            ex is ArgumentException
                                or IOException
                                or NotSupportedException)
                        {
                            // Preserve unresolved references.
                        }

                        string targetId;

                        if (path is not null &&
                            documents.TryGetValue(path, out var target))
                        {
                            targetId = DocumentId(target);
                        }
                        else
                        {
                            targetId = graph.AddNode(new(
                                $"unresolved:{path ?? document.Path + ":" + reference}",
                                reference,
                                RuneGraphNodeKind.Unresolved
                            ));
                        }

                        graph.AddEdge(
                            ownerId,
                            targetId,
                            kind == RuneSyntaxKind.Import
                                ? RuneGraphEdgeKind.Imports
                                : RuneGraphEdgeKind.Extends
                        );

                        break;
                    }

                    case RuneSyntaxKind.Pass:
                    case RuneSyntaxKind.StageBlock:
                    {
                        var name = child.Branches
                            .ElementAtOrDefault(
                                kind == RuneSyntaxKind.Pass ? 1 : 0)?
                            .Token.Content.Trim('"');

                        var id = graph.AddNode(new(
                            $"{ownerId}:{kind}:{child.Token.Offset}",
                            name ?? kind.ToString(),
                            kind == RuneSyntaxKind.Pass
                                ? RuneGraphNodeKind.Pass
                                : RuneGraphNodeKind.Stage,
                            document.Path,
                            child.Token.Offset,
                            child.Token.Length
                        ));

                        graph.AddEdge(
                            ownerId, id, RuneGraphEdgeKind.Contains);

                        Visit(document, child, id);
                        break;
                    }
                }
            }
        }
    }

    private static void CollectStages(
        RuneGraph graph,
        RuneLinkedProgram linked,
        string shaderId)
    {
        foreach (var stage in linked.Stages)
        {
            var passId = graph.AddNode(new(
                GetPassId(shaderId, stage.Pass),
                stage.Pass,
                RuneGraphNodeKind.Pass
            ));

            graph.AddEdge(
                shaderId, passId, RuneGraphEdgeKind.Contains);

            var stageId = graph.AddNode(new(
                $"{passId}:stage:{stage.Stage}",
                stage.IsGenerated
                    ? $"{stage.Stage} (generated)"
                    : stage.Stage,
                RuneGraphNodeKind.Stage,
                stage.Source?.Path,
                stage.Source?.Syntax.Token.Offset,
                stage.Source?.Syntax.Token.Length
            ));

            graph.AddEdge(
                passId, stageId, RuneGraphEdgeKind.Contains);

            foreach (var module in stage.Modules)
            {
                var moduleId = graph.AddNode(new(
                    $"document:{module.Module.Path}",
                    module.Module.Name,
                    RuneGraphNodeKind.Module,
                    module.Module.Path
                ));

                graph.AddEdge(
                    stageId,
                    moduleId,
                    RuneGraphEdgeKind.Imports
                );

                foreach (var source in module.Sources)
                {
                    var sourceId = graph.AddNode(new(
                        $"{moduleId}:source:{source.Syntax.Token.Offset}",
                        "Slang Source",
                        RuneGraphNodeKind.ExternalSource,
                        source.Path,
                        source.Syntax.Token.Offset,
                        source.Syntax.Token.Length
                    ));

                    graph.AddEdge(
                        moduleId,
                        sourceId,
                        RuneGraphEdgeKind.Contains
                    );

                    graph.AddEdge(
                        stageId,
                        sourceId,
                        RuneGraphEdgeKind.Reads
                    );
                }
            }
        }
    }

    private static void CollectInstanceSchemas(
        RuneGraph graph,
        RuneLinkedProgram linked,
        string shaderId)
    {
        foreach (var schema in linked.InstanceSchemas)
        {
            var schemaId = graph.AddNode(new(
                $"{shaderId}:schema:{schema.Module}",
                $"{schema.Module} [Tag: {schema.Tag}]",
                RuneGraphNodeKind.InstanceSchema
            ));

            graph.AddEdge(
                shaderId,
                schemaId,
                RuneGraphEdgeKind.Contains
            );

            var module = linked.Modules.FirstOrDefault(m => m.Name == schema.Module);

            if (module is not null)
            {
                var moduleId = graph.AddNode(new(
                    $"document:{module.Path}",
                    module.Name,
                    RuneGraphNodeKind.Module,
                    module.Path
                ));

                graph.AddEdge(
                    moduleId,
                    schemaId,
                    RuneGraphEdgeKind.Contains
                );
            }

            foreach (var property in schema.Properties)
            {
                var part = property.Parts.FirstOrDefault();

                var type = part?.Syntax.Branches
                    .ElementAtOrDefault(0)?.Token.Content;

                var propertyId = graph.AddNode(new(
                    $"{schemaId}:property:{property.Name}",
                    $"{type} {property.Name}",
                    RuneGraphNodeKind.InstanceProperty,
                    part?.Path,
                    part?.Syntax.Token.Offset,
                    part?.Syntax.Token.Length
                ));

                graph.AddEdge(
                    schemaId,
                    propertyId,
                    RuneGraphEdgeKind.Contains
                );
            }
        }
    }

    private static void CollectInheritance(
        RuneGraph graph,
        RuneSemanticResult semantic)
    {
        var comparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var documents = semantic.Dependencies
            .ToDictionary(d => d.Path, comparer);

        if (semantic.Root is { } root)
            documents[root.Path] = root;

        string AddDocument(RuneSemanticDocument document)
        {
            return graph.AddNode(new(
                $"document:{document.Path}",
                document.Name,
                document.IsModule
                    ? RuneGraphNodeKind.Module
                    : document.IsAbstract
                        ? RuneGraphNodeKind.AbstractShader
                        : RuneGraphNodeKind.Shader,
                document.Path,
                document.Syntax.Token.Offset,
                document.Syntax.Token.Length
            ));
        }

        foreach (var document in documents.Values)
        {
            if (document.IsModule)
                continue;

            var shaderId = AddDocument(document);

            foreach (var node in document.Syntax.Branches)
            {
                switch ((RuneSyntaxKind)node.Token.Type)
                {
                    case RuneSyntaxKind.Extends:
                    {
                        var reference = node.Branches
                            .ElementAtOrDefault(1)?
                            .Token.Content.Trim('"');

                        if (string.IsNullOrEmpty(reference))
                            break;

                        string? path = null;

                        try
                        {
                            path = Path.GetFullPath(
                                reference.Replace(
                                    '\\', Path.DirectorySeparatorChar),
                                Path.GetDirectoryName(document.Path)!
                            );
                        }
                        catch (Exception ex) when (
                            ex is ArgumentException
                                or IOException
                                or NotSupportedException)
                        {
                            // Preserve unresolved inheritance.
                        }

                        var parentId =
                            path is not null &&
                            documents.TryGetValue(path, out var parent) &&
                            !parent.IsModule
                                ? AddDocument(parent)
                                : graph.AddNode(new(
                                    $"unresolved:{path ?? document.Path + ":" + reference}",
                                    reference,
                                    RuneGraphNodeKind.Unresolved
                                ));

                        graph.AddEdge(
                            shaderId,
                            parentId,
                            RuneGraphEdgeKind.Extends
                        );

                        break;
                    }

                    case RuneSyntaxKind.InheritanceOperation:
                    {
                        var operation = node.Branches
                            .ElementAtOrDefault(0)?.Token.Content;

                        var componentKind = node.Branches
                            .ElementAtOrDefault(1)?.Token.Content;

                        var componentName = node.Branches
                            .ElementAtOrDefault(2)?
                            .Token.Content.Trim('"');

                        if (string.IsNullOrEmpty(componentName))
                            break;

                        RuneGraphEdgeKind? relation = operation switch
                        {
                            "Add" => RuneGraphEdgeKind.Adds,
                            "Override" => RuneGraphEdgeKind.Overrides,
                            "Replace" => RuneGraphEdgeKind.Replaces,
                            "Remove" => RuneGraphEdgeKind.Removes,
                            "Extend" => RuneGraphEdgeKind.ExtendsComponent,
                            _ => null
                        };

                        if (relation is null)
                            break;

                        var kind = componentKind switch
                        {
                            "Pass" => RuneGraphNodeKind.Pass,
                            "Property" => RuneGraphNodeKind.Property,
                            "Binding" => RuneGraphNodeKind.Binding,
                            "RenderTarget" => RuneGraphNodeKind.RenderTarget,
                            _ => RuneGraphNodeKind.Unresolved
                        };

                        var componentId = graph.AddNode(new(
                            $"{shaderId}:operation:{node.Token.Offset}",
                            $"{componentKind} {componentName}",
                            kind,
                            document.Path,
                            node.Token.Offset,
                            node.Token.Length
                        ));

                        graph.AddEdge(
                            shaderId,
                            componentId,
                            relation.Value,
                            operation
                        );

                        break;
                    }
                }
            }
        }
    }

    private static void CollectProperties(
        RuneGraph graph,
        RuneLinkedProgram linked,
        string shaderId)
    {
        foreach (var component in linked.Components)
        {
            if (component.Kind != "Property")
                continue;

            var part = component.Parts.FirstOrDefault();

            if (part is null)
                continue;

            var type = part.Syntax.Branches
                           .ElementAtOrDefault(0)?.Token.Content
                       ?? "Unknown";

            var propertyId = graph.AddNode(new(
                $"{shaderId}:property:{component.Name}",
                $"{type} {component.Name}",
                RuneGraphNodeKind.Property,
                part.Path,
                part.Syntax.Token.Offset,
                part.Syntax.Token.Length
            ));

            graph.AddEdge(
                shaderId,
                propertyId,
                RuneGraphEdgeKind.Contains
            );

            foreach (var declaration in component.Parts)
            {
                var owner = linked.Modules.FirstOrDefault(module => string.Equals(
                        module.Path,
                        declaration.Path,
                        OperatingSystem.IsWindows()
                            ? StringComparison.OrdinalIgnoreCase
                            : StringComparison.Ordinal
                    )
                );

                if (owner is null)
                    continue;

                var ownerId = graph.AddNode(new(
                    $"document:{owner.Path}",
                    owner.Name,
                    RuneGraphNodeKind.Module,
                    owner.Path,
                    owner.Syntax.Token.Offset,
                    owner.Syntax.Token.Length
                ));

                graph.AddEdge(
                    propertyId,
                    ownerId,
                    RuneGraphEdgeKind.DeclaredIn
                );
            }
        }
    }

    private static string GetTargetId(
        string shaderId,
        string name)
    {
        return $"{shaderId}:target:{name}";
    }

    private static string GetPropertyId(
        string shaderId,
        string name)
    {
        return $"{shaderId}:property:{name}";
    }

    private static string GetBindingId(
        string shaderId,
        string name)
    {
        return $"{shaderId}:binding:{name}";
    }

    private static void CollectResources(
        RuneGraph graph,
        RuneShaderDefinition definition,
        string shaderId)
    {
        var targets = definition.RenderTargets
            .Select(target => target.Name)
            .ToHashSet(StringComparer.Ordinal);

        string AddTarget(string name)
        {
            return graph.AddNode(new(
                GetTargetId(shaderId, name),
                name,
                targets.Contains(name)
                    ? RuneGraphNodeKind.RenderTarget
                    : RuneGraphNodeKind.ExternalResource
            ));
        }

        // Render targets

        foreach (var target in definition.RenderTargets)
        {
            var targetId = AddTarget(target.Name);

            graph.AddEdge(
                shaderId,
                targetId,
                RuneGraphEdgeKind.Contains
            );

            if (target.RelativeTo is { } relative)
            {
                graph.AddEdge(
                    targetId,
                    AddTarget(relative),
                    RuneGraphEdgeKind.RelativeTo
                );
            }
        }

        // Resource bindings

        foreach (var binding in definition.Bindings)
        {
            var bindingId = graph.AddNode(new(
                GetBindingId(shaderId, binding.TargetName),
                binding.TargetName,
                RuneGraphNodeKind.Binding
            ));

            var sourceId = graph.AddNode(new(
                $"external:{binding.SourceKind}:{binding.SourceName}",
                $"{binding.SourceKind}: {binding.SourceName}",
                RuneGraphNodeKind.ExternalResource
            ));

            var propertyId = graph.AddNode(new(
                GetPropertyId(shaderId, binding.TargetName),
                binding.TargetName,
                RuneGraphNodeKind.Property
            ));

            graph.AddEdge(
                shaderId,
                bindingId,
                RuneGraphEdgeKind.Contains
            );

            graph.AddEdge(
                sourceId,
                bindingId,
                RuneGraphEdgeKind.Binds
            );

            graph.AddEdge(
                bindingId,
                propertyId,
                RuneGraphEdgeKind.Binds,
                binding.Transpose ? "Transpose" : null
            );
        }

        // Pass resource access

        for (var index = 0; index < definition.Passes.Count; index++)
        {
            var pass = definition.Passes[index];

            if (pass.Execution is not { } execution)
                continue;

            var passId = graph.AddNode(new(
                GetPassId(shaderId, pass.Name, index),
                string.IsNullOrEmpty(pass.Name)
                    ? $"Pass {index}"
                    : pass.Name,
                RuneGraphNodeKind.Pass
            ));

            graph.AddEdge(
                shaderId,
                passId,
                RuneGraphEdgeKind.Contains
            );

            if (!string.IsNullOrEmpty(execution.Target))
            {
                graph.AddEdge(
                    passId,
                    AddTarget(execution.Target),
                    RuneGraphEdgeKind.Writes
                );
            }

            if (execution.InputColor is { } color)
            {
                graph.AddEdge(
                    AddTarget(color),
                    passId,
                    RuneGraphEdgeKind.Reads,
                    $"Color [{execution.InputColorIndex}]"
                );
            }

            if (execution.InputIds is { } ids)
            {
                graph.AddEdge(
                    AddTarget(ids),
                    passId,
                    RuneGraphEdgeKind.Reads,
                    $"IDs [{execution.InputIdsIndex}]"
                );
            }

            if (execution.InputDepth is { } depth)
            {
                graph.AddEdge(
                    AddTarget(depth),
                    passId,
                    RuneGraphEdgeKind.Reads,
                    "Depth"
                );
            }

            foreach (var input in execution.TextureInputs)
            {
                var propertyId = graph.AddNode(new(
                    GetPropertyId(shaderId, input.Property),
                    input.Property,
                    RuneGraphNodeKind.Property
                ));

                graph.AddEdge(
                    AddTarget(input.Target),
                    propertyId,
                    RuneGraphEdgeKind.Binds,
                    input.Attachment.ToString()
                );

                graph.AddEdge(
                    propertyId,
                    passId,
                    RuneGraphEdgeKind.Reads
                );
            }
        }
    }
}