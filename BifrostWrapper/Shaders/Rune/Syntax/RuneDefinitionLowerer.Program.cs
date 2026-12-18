using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using SynLex.SyntacticAnalysis;
using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

public partial class RuneShaderDefinition
{
    [SerializableField] private List<RuneStageModules> _stageModules = [];

    public IReadOnlyList<RuneModuleSource> GetModulesForStage(string? pass, ShaderType stage) =>
        _stageModules.FirstOrDefault(x => x.Pass == pass && x.Stage == stage)?.Modules ?? Modules;

    /// <summary>AST frontend used by the public Parse API.</summary>
    public static RuneShaderDefinition ParseLinked(string text, string? path = null, Func<string, string>? read = null)
    {
        read ??= File.ReadAllText;
        path = GetDefinitionPath(path) ?? Path.Combine(Directory.GetCurrentDirectory(), "__inline__.rune");
        var semantic = RuneSemanticAnalyzer.Analyze(path, new RuneSourceText(path, text),
            p => new RuneSourceText(p, read(p)));
        var linked = RuneLinker.Link(semantic);
        if (!linked.IsSuccess && linked.Diagnostics.FirstOrDefault() is { } diagnostic)
        {
            var diagnosticText = text;
            if (!DefinitionPathComparer.Equals(path, diagnostic.Path))
            {
                try { diagnosticText = read(diagnostic.Path); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or KeyNotFoundException) { diagnosticText = ""; }
            }
            var offset = Math.Clamp(diagnostic.Offset, 0, diagnosticText.Length);
            var line = diagnosticText[..offset].Count(c => c == '\n');
            var column = offset - (offset == 0 ? -1 : diagnosticText.LastIndexOf('\n', offset - 1)) - 1;
            throw new RuneSyntaxException($"{diagnostic.Path}: {diagnostic.Message}", line, column: column, length: diagnostic.Length);
        }
        var definition = FromLinked(linked, read);
        definition._authoredSource = text;
        definition._parentPaths.AddRange(semantic.Dependencies.Where(d => !d.IsModule).Select(d => d.Path));
        return definition;
    }

    public static RuneShaderDefinition FromLinked(RuneLinkedProgram program, Func<string, string>? read = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (!program.IsSuccess || program.Root is null || program.Root.IsModule)
            throw new FormatException("Expected linked shader: " + string.Join("\n", program.Diagnostics.Select(d => $"{d.Path}:{d.Offset}: {d.Message}")));
        read ??= File.ReadAllText;
        if (program.Components.Where(c => c.Kind == "Pass").GroupBy(c => c.Name).Any(g => g.Count() > 1))
            throw new FormatException("Linked frontend requires unique pass names.");
        var definition = new RuneShaderDefinition(program.Root.Name,
            program.Components.Where(c => c.Kind == "Property").Select(RuneDefinitionLowerer.LowerProperty),
            program.Components.Where(c => c.Kind == "Binding").Select(RuneDefinitionLowerer.LowerBinding),
            program.Components.Where(c => c.Kind == "Pass").Select(c => LowerPass(c, program, read)),
            program.Components.Where(c => c.Kind == "RenderTarget").Select(LowerTarget));
        definition.IsAbstract = program.Root.IsAbstract;
        definition.Parent = program.Root.Syntax.Branches.FirstOrDefault(n => n.Token.Type == (int)RuneSyntaxKind.Extends)?.Branches.ElementAt(1).Token.Content.Trim('"');
        foreach (var module in program.Modules)
        {
            var schema = program.InstanceSchemas.SingleOrDefault(s => s.Module == module.Name);
            definition._modules.Add(new RuneModuleSource(module.Name, module.Path, "", 0, [], [],
                schema?.Properties.Select(RuneDefinitionLowerer.LowerProperty).ToList()));
        }
        definition.LinkInstanceSchemas();
        foreach (var contract in program.Contracts)
        {
            definition._contracts.Add(contract.Alias, contract.Interface);
            if (contract.Dispatch is { } dispatch)
            {
                string At(int i) => dispatch.Syntax.Branches.ElementAt(i).Token.Content.Trim('"');
                definition._dispatch.Add(contract.Alias, (At(3), At(5), At(7)));
            }
        }
        foreach (var choice in program.Implementations)
        {
            var isDynamic = definition._dispatch.ContainsKey(choice.Alias);
            definition._implementations.Add((choice.Alias, isDynamic ? choice.Id : null, isDynamic ? null : choice.Type), choice.Type);
        }
        var implementationIds = program.Implementations
            .GroupBy(choice => choice.Type, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Id, StringComparer.Ordinal);
        definition.LinkContracts(program.Root.Path, implementationIds);
        foreach (var stage in program.Stages)
        {
            var modules = new List<RuneModuleSource>();
            // Preserve global schema tags even when a module has no executable code in this stage.
            foreach (var selected in stage.Modules)
            {
                var original = definition._modules.Single(m => m.Name == selected.Module.Name);
                var code = new System.Text.StringBuilder();
                foreach (var part in selected.Sources)
                {
                    var body = RuneDefinitionLowerer.ReadBody(part, read);
                    code.Append("#line ").Append(body.FirstLine + 1).Append(" \"")
                        .Append(body.Document.Replace("\\", "\\\\").Replace("\"", "\\\"")).AppendLine("\"");
                    code.AppendLine(body.Code);
                }
                modules.Add(new RuneModuleSource(original.Name, original.Document, code.ToString(), 0, [], [], original.InstanceProperties.ToList()));
            }
            foreach (var module in definition._modules.Where(m => m.InstanceProperties.Count != 0 && modules.All(x => x.Name != m.Name)))
                modules.Add(module);
            // Keep global IDs, but emit only implementations whose module has executable source here.
            if (!stage.IsGenerated && !definition.IsAbstract)
            {
                var contractModule = definition.BuildStageContracts(program.Root.Path, modules);
                if (contractModule != null) modules.Add(contractModule);
            }
            definition._stageModules.Add(new RuneStageModules(stage.Pass, ParseStageType(stage.Stage), modules));
        }
        return definition;
    }

    private static IEnumerable<AbstractSyntaxTree> Directives(RuneLinkedComponent component) =>
        component.Parts.SelectMany(p => p.Syntax.Branches).Where(n => n.Token.Type == (int)RuneSyntaxKind.Directive);

    private static ShaderRenderTargetDefinition LowerTarget(RuneLinkedComponent component)
    {
        // Reuse the legacy target value decoder, not the shader document parser.
        var lines = new[] { "{" }.Concat(Directives(component).Select(n => n.Token.Content)).Append("}").ToArray();
        var index = 0;
        return ParseTarget(lines, ref index, $"RenderTarget \"{component.Name}\"");
    }

    private static IEnumerable<string> DirectiveLines(AbstractSyntaxTree node)
    {
        if (!node.Branches.Any(n => n.Token.Content == "{")) { yield return node.Token.Content; yield break; }
        foreach (var child in node.Branches)
            foreach (var line in DirectiveLines(child)) yield return line;
    }

    private static ShaderPassDefinition LowerPass(RuneLinkedComponent component, RuneLinkedProgram program, Func<string, string> read)
    {
        ShaderRenderState? state = null;
        ShaderPassExecution? execution = null;
        var drawDeclared = false;
        foreach (var directive in Directives(component))
        {
            var line = directive.Token.Content.Trim();
            if (directive.Branches.FirstOrDefault()?.Token.Content == "Stencil" && directive.Branches.Any(n => n.Token.Content == "{"))
            {
                var stencilLines = DirectiveLines(directive).Skip(1).ToArray();
                var stencilIndex = 0;
                state = ParseRenderState(stencilLines, ref stencilIndex, "Stencil", state ?? new ShaderRenderState());
                continue;
            }
            if (TryParseExecution(line, execution ?? new ShaderPassExecution(), out var next))
            {
                execution = next;
                drawDeclared |= StateTokens(line)[0] == "Draw";
            }
            else
            {
                var index = 0;
                state = ParseRenderState([], ref index, line, state ?? new ShaderRenderState());
            }
        }
        var stages = program.Stages.Where(s => s.Pass == component.Name).Select(s => RuneDefinitionLowerer.LowerStage(s, read)).ToList();
        if (!drawDeclared && execution != null && stages.Count == 1 && stages[0].Type == ShaderType.ComputeShader)
            execution = execution with { Draw = ShaderPassDrawMode.Compute };
        if (stages.Count == 0 && program.Root?.IsAbstract != true) throw new FormatException($"Pass '{component.Name}' has no stages.");
        return new ShaderPassDefinition(component.Name, stages, state, execution);
    }
}

public sealed class RuneStageModules
{
    [SerializableField] public string Pass { get; private set; }
    [SerializableField] public ShaderType Stage { get; private set; }
    [SerializableField] private List<RuneModuleSource> _modules;
    public IReadOnlyList<RuneModuleSource> Modules => _modules;
    private RuneStageModules() : this("", default, []) { }
    internal RuneStageModules(string pass, ShaderType stage, List<RuneModuleSource> modules)
    { Pass = pass; Stage = stage; _modules = modules; }
}
