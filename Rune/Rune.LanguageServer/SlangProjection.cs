using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>An authored stage plus the real runtime-generated preamble; generated locations are read-only.</summary>
internal sealed class SlangProjection
{
    internal RuneSyntaxResult Syntax { get; }
    internal RuneToken Body { get; }
    internal RuneSourceText Source { get; }
    internal int PrefixLength { get; }
    internal IReadOnlyList<RuneToken> Tokens { get; }
    internal int Version { get; set; } = 1;

    internal SlangProjection(RuneSyntaxResult syntax, RuneToken body, string path, bool includePreamble = true)
    {
        Syntax = syntax;
        Body = body;
        var outline = RuneSymbolProvider.Flatten(RuneSymbolProvider.GetSymbols(syntax)).ToArray();
        var position = syntax.Source.Position(body.Offset + Math.Min(1, body.Length));
        var passSymbol = outline.LastOrDefault(item => item.Category == "Pass" && Contains(syntax.Source, item.Range, body.Offset));
        var stageSymbol = outline.LastOrDefault(item => item.Category == "Stage" && Contains(syntax.Source, item.Range, body.Offset));
        var pass = syntax.Definition?.Passes.FirstOrDefault(item => item.Name == passSymbol?.Name || item.Name is null && passSymbol?.Name == "Pass");
        var stage = pass?.Stages.FirstOrDefault(item => item.Type.ToString().StartsWith(stageSymbol?.Name ?? "!", StringComparison.Ordinal) && !item.IsGenerated);
        var prefix = "";
        var suffix = "";
        if (includePreamble && syntax.Module is { } module)
        {
            var namespaces = module.Name.Split('/');
            prefix = ModulePreamble(syntax, body, module) + string.Concat(namespaces.Select(name => $"namespace {name} {{\n"));
            suffix = "\n" + string.Concat(namespaces.Select(_ => "}\n"));
        }
        else if (includePreamble && pass is not null && stage is not null)
        {
            var definition = syntax.Definition!;
            var isolated = new RuneShaderDefinition(definition.Name, definition.Properties, definition.Bindings, [pass], definition.RenderTargets);
            var request = new ShaderCompilationRequest(new("Vulkan", ShaderArtifactFormat.SpirV), new(stage.Type, ShaderSourceLanguage.Rune, "main", null, isolated.ToEditable(definition.Name ?? "Rune"))) { UseForgeParameters = true, PassName = pass.Name, RuneModules = definition.Modules };
            try
            {
                prefix = LoweredPrefix(request);
            }
            catch (Exception error) when (error is ArgumentException or FormatException or NotSupportedException or ShaderCompilationException) { }
        }
        PrefixLength = prefix.Length;
        Source = new(new Uri(path).AbsoluteUri, prefix + body.Text + suffix);
        Tokens = RuneLexer.Scan(new(syntax.Source.Document, body.Text)).Tokens.Where(token => token.Kind == RuneTokenKind.Identifier).Select(token => token with { Offset = token.Offset + PrefixLength }).ToArray();
    }

    private static string ModulePreamble(RuneSyntaxResult syntax, RuneToken body, RuneModuleSource module)
    {
        const string stageSource = "float4 main() : SV_Target { return float4(0); }";
        var stage = new ShaderStageDefinition(ShaderType.FragmentShader, ShaderSourceLanguage.Rune, "main", null, stageSource);
        var pass = new ShaderPassDefinition("Preview", [stage]);
        var preview = new RuneShaderDefinition("ModulePreview", module.Properties, module.Bindings, [pass]);
        try
        {
            if (RuneDocumentPath.FromFileUri(syntax.Source.Document) is { } modulePath)
            {
                // Use the live envelope for dependency resolution. Append the authored body only
                // after lowering so slangd locations continue to map exactly back to the editor.
                var stub = syntax.Source.Text[..body.Offset] + "\n" + syntax.Source.Text[(body.Offset + body.Length)..];
                var syntheticPath = Path.Combine(Path.GetDirectoryName(modulePath)!, "__rune_preview.rune");
                var shell = new RuneShaderDefinition("ModulePreview", [], [], [pass]).ToEditable("ModulePreview");
                var text = shell.Insert(shell.IndexOf('{') + 1, "\n    Import \"" + Path.GetFileName(modulePath) + "\"\n");
                var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                preview = RuneShaderDefinition.ParseWithSourceLocations(text, syntheticPath,
                    path => comparer.Equals(path, modulePath) ? stub : File.ReadAllText(path));
            }

            var flattened = new RuneShaderDefinition("ModulePreview", preview.Properties, preview.Bindings, [pass]);
            var request = new ShaderCompilationRequest(new("Vulkan", ShaderArtifactFormat.SpirV),
                new(ShaderType.FragmentShader, ShaderSourceLanguage.Rune, "main", null, flattened.ToEditable("ModulePreview")))
            {
                UseForgeParameters = true,
                PassName = pass.Name,
                RuneModules = preview.Modules
            };
            return LoweredPrefix(request);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or IOException or UnauthorizedAccessException or NotSupportedException or ShaderCompilationException)
        {
            return "";
        }
    }

    private static string LoweredPrefix(ShaderCompilationRequest request)
    {
        var lowered = new RuneSemanticToSlangLowerer().Lower(request).Stage;
        var code = lowered.Code!;
        var lines = lowered.SourceMap?.GeneratedPrefixLines ?? 0;
        var end = 0;
        for (var line = 0; line < lines; line++)
            end = code.IndexOf('\n', end) + 1;
        return code[..end];
    }

    internal RunePosition ToVirtual(RunePosition original) => Source.Position(PrefixLength + Syntax.Source.Offset(original) - Body.Offset);
    internal RuneRange? ToOriginal(RuneRange range)
    {
        var start = Source.Offset(range.Start);
        var end = Source.Offset(range.End);
        if (start < PrefixLength || end < start || end > PrefixLength + Body.Length) return null;
        return new(Syntax.Source.Position(Body.Offset + start - PrefixLength), Syntax.Source.Position(Body.Offset + end - PrefixLength));
    }
    internal RuneToken? At(RunePosition original)
    {
        var offset = Source.Offset(ToVirtual(original));
        return Tokens.FirstOrDefault(token => offset >= token.Offset && offset < token.Offset + token.Length) ?? Tokens.FirstOrDefault(token => offset == token.Offset + token.Length);
    }
    internal static bool Contains(RuneSourceText source, RuneRange range, int offset) => offset >= source.Offset(range.Start) && offset <= source.Offset(range.End);
}
