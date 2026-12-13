using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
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
        if (includePreamble && pass is not null && stage is not null)
        {
            var definition = syntax.Definition!;
            var isolated = new IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax.RuneShaderDefinition(definition.Name, definition.Properties, definition.Bindings, [pass], definition.RenderTargets);
            var request = new ShaderCompilationRequest(new("Vulkan", ShaderArtifactFormat.SpirV), new(stage.Type, ShaderSourceLanguage.Rune, "main", null, isolated.ToEditable(definition.Name ?? "Rune"))) { UseForgeParameters = true, PassName = pass.Name };
            try
            {
                var lowered = new RuneSemanticToSlangLowerer().Lower(request).Stage.Code!;
                var marker = lowered.IndexOf("#line", StringComparison.Ordinal);
                if (marker >= 0) prefix = lowered[..marker];
            }
            catch (Exception error) when (error is ArgumentException or FormatException or NotSupportedException or ShaderCompilationException) { }
        }
        PrefixLength = prefix.Length;
        Source = new(new Uri(path).AbsoluteUri, prefix + body.Text);
        Tokens = RuneLexer.Scan(new(syntax.Source.Document, body.Text)).Tokens.Where(token => token.Kind == RuneTokenKind.Identifier).Select(token => token with { Offset = token.Offset + PrefixLength }).ToArray();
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
