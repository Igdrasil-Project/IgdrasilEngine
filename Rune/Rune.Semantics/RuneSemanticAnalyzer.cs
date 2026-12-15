using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Headless contract validation using the same model/layout/schedule validators as Forge.</summary>
public static class RuneSemanticAnalyzer
{
    public static IReadOnlyList<RuneDiagnostic> Analyze(RuneSyntaxResult syntax)
    {
        var diagnostics=syntax.Diagnostics.ToList(); var definition=syntax.Definition;
        if(definition is null || diagnostics.Any(item=>item.Severity==RuneDiagnosticSeverity.Error)) return diagnostics;
        RuneRange Locate(string name) => syntax.Lexical.Tokens.FirstOrDefault(token=>token.Text.Trim('"')==name) is { } token
            ? new(syntax.Source.Position(token.Offset),syntax.Source.Position(token.Offset+token.Length)) : syntax.Source.LineRange(0);
        void Error(string code,string message,string name) => diagnostics.Add(new(code,RuneDiagnosticSeverity.Error,message,syntax.Source.Document,Locate(name)));
        void Duplicates(IEnumerable<string> names,string kind)
        {
            foreach(var group in names.GroupBy(name=>name,StringComparer.Ordinal).Where(group=>group.Count()>1))
                Error("RUNE2001",$"Duplicate {kind} '{group.Key}'.",group.Key);
        }
        Duplicates(definition.Properties.Select(item=>item.Name),"property");
        Duplicates(definition.RenderTargets.Select(item=>item.Name),"render target");
        Duplicates(definition.Passes.Where(item=>item.Name is not null).Select(item=>item.Name!),"pass");
        foreach(var property in definition.Properties)
            try { property.CreateDefaultValue(); }
            catch(Exception error) when(error is FormatException or ArgumentException or OverflowException) { Error("RUNE2002",error.Message,property.Name); }
        try { var layout=new ForgeParameterLayout(definition.Properties); layout.ValidateBindings(definition.Bindings); using var defaults=new ForgeParameters(definition.Properties); }
        catch(NotSupportedException error) { diagnostics.Add(new("RUNE2003",RuneDiagnosticSeverity.Warning,error.Message+" The active Forge backend may not support this property.",syntax.Source.Document,syntax.Source.LineRange(0))); }
        catch(Exception error) when(error is ArgumentException or FormatException or OverflowException) { Error("RUNE2004",error.Message,definition.Properties.FirstOrDefault()?.Name ?? ""); }
        foreach(var pass in definition.Passes)
        {
            Duplicates(pass.Stages.Select(stage=>stage.Type.ToString()),"shader stage");
            var compute=pass.Execution?.Draw==ShaderPassDrawMode.Compute || pass.Stages.Any(stage=>stage.Type==ShaderType.ComputeShader);
            if(!definition.IsAbstract && (compute ? pass.Stages.Count!=1 || pass.Stages[0].Type!=ShaderType.ComputeShader :
                !pass.Stages.Any(stage=>stage.Type==ShaderType.VertexShader) || !pass.Stages.Any(stage=>stage.Type==ShaderType.FragmentShader)))
                Error("RUNE2005","Pass requires a compute stage or vertex and fragment stages.",pass.Name ?? "");
        }
        if(!definition.IsAbstract && (definition.RenderTargets.Count>0 || definition.Passes.Any(pass=>pass.Execution is not null)))
            try { _=new ForgeRenderPipelinePlan(definition); }
            catch(Exception error) when(error is ArgumentException or InvalidOperationException or NotSupportedException)
            { Error("RUNE2100",error.Message,definition.RenderTargets.FirstOrDefault(target=>error.Message.Contains(target.Name,StringComparison.Ordinal))?.Name ?? definition.Passes.FirstOrDefault()?.Name ?? ""); }
        foreach(var external in definition.RenderTargets.Where(target=>target.External))
            diagnostics.Add(new("RUNE2200",RuneDiagnosticSeverity.Information,$"External '{external.Name}' is supplied by the caller; dimensions and actual attachments are validated at runtime.",syntax.Source.Document,Locate(external.Name)));
        if(!definition.IsAbstract && !diagnostics.Any(item=>item.Severity==RuneDiagnosticSeverity.Error)) diagnostics.AddRange(RuneDescriptorAnalyzer.Analyze(syntax));
        return diagnostics.AsReadOnly();
    }
}
