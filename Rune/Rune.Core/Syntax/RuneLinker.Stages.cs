using SynLex.SyntacticAnalysis;

namespace IgdrasilEngine.RuneTooling.Core.Syntax;

public sealed record RuneLinkedStageModule(RuneSemanticDocument Module, IReadOnlyList<RuneLinkedPart> Sources);
public sealed record RuneLinkedStage(string Pass, string Stage, bool IsGenerated,
    RuneLinkedPart? Source, IReadOnlyList<RuneLinkedStageModule> Modules);

public sealed partial class RuneLinker
{
    private static bool IsStage(AbstractSyntaxTree node) => Is(node, RuneSyntaxKind.Stage) || Is(node, RuneSyntaxKind.StageBlock);

    private RuneLinkedStage[] BuildStages()
    {
        var result = new List<RuneLinkedStage>();
        foreach (var pass in _components.Where(c => c.Kind == "Pass").ToArray())
        {
            var declarations = pass.Parts.SelectMany(p => p.Syntax.Branches.Where(IsStage)
                .Select(n => new RuneLinkedPart(p.Path, n))).ToArray();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var declaration in declarations)
            {
                var name = Text(declaration.Syntax, 0);
                if (!names.Add(name)) { Error(declaration, "Duplicate stage."); continue; }
                var source = GetSource(declaration);
                if (source == null) { Error(declaration, "Stage requires Source."); continue; }
                result.Add(new(pass.Name, name, false, source, StageModules(name, declaration)));
            }
            var fullscreen = pass.Parts.SelectMany(p => p.Syntax.Branches)
                .Any(n => Is(n, RuneSyntaxKind.Directive) && Text(n, 0) == "Draw" && Text(n, 1) == "Fullscreen");
            if (fullscreen && !names.Contains("Vertex")) result.Add(new(pass.Name, "Vertex", true, null, []));
        }
        return result.ToArray();
    }

    private RuneLinkedPart? GetSource(RuneLinkedPart declaration)
    {
        if (Is(declaration.Syntax, RuneSyntaxKind.Stage)) return declaration;
        var sources = declaration.Syntax.Branches.Where(n => Is(n, RuneSyntaxKind.Stage)).ToArray();
        if (sources.Length > 1) Error(declaration, "Duplicate Source in stage block.");
        return sources.Length == 0 ? null : new(declaration.Path, sources[0]);
    }

    private RuneLinkedStageModule[] StageModules(string stage, RuneLinkedPart declaration)
    {
        var result = new List<RuneLinkedStageModule>();
        var visited = new HashSet<string>(_documents.Comparer);
        foreach (var import in _globalImports) VisitImport(import);
        if (Is(declaration.Syntax, RuneSyntaxKind.StageBlock))
            foreach (var import in declaration.Syntax.Branches.Where(n => Is(n, RuneSyntaxKind.Import)))
                VisitImport(new(declaration.Path, import));
        return result.ToArray();

        void VisitImport(RuneLinkedPart import)
        {
            if (!_documents.TryGetValue(import.Path, out var owner)) return;
            if (Resolve(owner, import.Syntax, true) is { } module) Visit(module);
        }

        void Visit(RuneSemanticDocument module)
        {
            if (!visited.Add(module.Path)) return;
            VisitModule(module); // Global ABI includes even stage-local module resources.
            foreach (var import in Nodes(module, RuneSyntaxKind.Import)) VisitImport(Part(module, import));
            var specializations = module.Syntax.Branches.Where(n => IsStage(n) && Text(n, 0) == stage).ToArray();
            if (specializations.Length > 1) Error(Part(module, specializations[1]), "Duplicate module specialization.");
            var sources = Nodes(module, RuneSyntaxKind.Stage).Where(n => Text(n, 0) == "Source").Select(n => Part(module, n)).ToList();
            if (sources.Count > 1) Error(sources[1], "Duplicate common module Source.");
            foreach (var specialization in specializations)
            {
                if (Is(specialization, RuneSyntaxKind.StageBlock))
                    foreach (var import in specialization.Branches.Where(n => Is(n, RuneSyntaxKind.Import))) VisitImport(Part(module, import));
                if (GetSource(Part(module, specialization)) is { } source) sources.Add(source);
            }
            result.Add(new(module, sources.ToArray()));
        }
    }
}
