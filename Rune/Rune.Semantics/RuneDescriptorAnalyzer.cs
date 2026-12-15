using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Conditional descriptor-alias warnings, derived from actual emitted bindings, without pretending to analyze all Slang resource liveness.</summary>
internal static class RuneDescriptorAnalyzer
{
    internal static IEnumerable<RuneDiagnostic> Analyze(RuneSyntaxResult syntax)
    {
        var definition=syntax.Definition!;
        foreach(var pass in definition.Passes)
        foreach(var stage in pass.Stages.Where(stage=>stage.Code?.Contains("vk::binding",StringComparison.Ordinal)==true))
        {
            var isolated=new RuneShaderDefinition(definition.Name,definition.Properties,definition.Bindings,[new(pass.Name,[stage],pass.RenderState,pass.Execution)],definition.RenderTargets);
            string? emitted=null;
            try
            {
                emitted=new RuneSemanticToSlangLowerer().Lower(new(new("Vulkan",ShaderArtifactFormat.SpirV),
                    new(stage.Type,ShaderSourceLanguage.Rune,"main",null,isolated.ToEditable(definition.Name ?? "Rune"))) {UseForgeParameters=true,PassName=pass.Name,RuneModules=definition.Modules}).Stage.Code;
            }
            catch(Exception error) when(error is ArgumentException or FormatException or NotSupportedException or ShaderCompilationException) { }
            if(emitted is null) continue;
            var bindings=Regex.Matches(emitted,@"vk::binding\s*\(\s*(?<binding>\d+)\s*(?:,\s*(?<set>\d+)\s*)?\)").Cast<Match>()
                .GroupBy(match=>(Set:match.Groups["set"].Success?match.Groups["set"].Value:"0",Binding:match.Groups["binding"].Value));
            foreach(var group in bindings.Where(group=>group.Count()>1))
                yield return new("RUNE2300",RuneDiagnosticSeverity.Warning,$"Multiple emitted declarations use set {group.Key.Set}, binding {group.Key.Binding} in {pass.Name}/{stage.Type}. Check aliasing against generated resources. Optimized-away or compatible aliases can be legal; actual usage must be validated by the active backend.",syntax.Source.Document,
                    syntax.Source.LineRange(stage.SourceMap?.FirstLine ?? 0));
        }
    }
}
