using IgdrasilEngine.RuneTooling.Core.Lexer;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using SynLex.LanguageServices;
using SynLex.SyntacticAnalysis;

namespace IgdrasilEngine.RuneTooling.Core.LanguageServices;

/// <summary>Initial editor queries; accepts incomplete syntax and optional semantic snapshots.</summary>
public static class RuneEditorServices
{
    private static readonly Dictionary<string, string> Documentation = new(StringComparer.Ordinal)
    {
        ["Shader"] = "Declares a shader definition.",
        ["Abstract"] = "Declares a base shader that cannot be executed directly.",
        ["Extends"] = "Inherits components and contracts from a base shader.",
        ["Import"] = "Imports a module relative to the declaring document.",
        ["Module"] = "Declares a reusable namespace of Slang code and properties.",
        ["Source"] = "Embedded Slang source or an external source path.",
        ["Properties"] = "Declares shared material properties.",
        ["InstanceProperties"] = "Declares numeric properties stored per module instance.",
        ["Requires"] = "Declares a required interface contract.",
        ["Implements"] = "Selects a concrete implementation of a contract.",
        ["Dispatch"] = "Declares dynamic dispatch for a contract.",
        ["Extend"] = "Adds distinct stages to an inherited pass.",
        ["Override"] = "Replaces an inherited component subject to compatibility checks.",
        ["Replace"] = "Replaces an inherited component.",
        ["Remove"] = "Removes an inherited component.",
        ["Add"] = "Adds a new component.",
        ["Float"] = "32-bit floating-point property.",
        ["Vertex"] = "Vertex stage or vertex-specific module source.",
        ["Fragment"] = "Fragment stage or fragment-specific module source.",
        ["Geometry"] = "Geometry stage or geometry-specific module source.",
        ["Compute"] = "Compute stage or compute-specific module source."
    };

    public static HoverInfo? Hover(RuneSourceText source, int offset, RuneSemanticResult? semantic = null)
    {
        var tokens = RuneLexer.Tokenize(source).Tokens;
        if (tokens == null) return null;
        foreach (var token in tokens.Where(token => offset >= token.Offset && offset < token.EndOffset))
        {
            if (token.Type is (int)RuneLexer.Kind.EmbeddedSource or (int)RuneLexer.Kind.UnclosedSource) return null;
            var name = token.Content.Trim('"');
            if (token.Type == (int)RuneLexer.Kind.Identifier && Documentation.TryGetValue(name, out var doc)) return new(token.Offset, token.Length, $"**{name}**\n\n{doc}");
            // Only declaration-site matches are unambiguous without a reference index.
            var symbol = semantic?.Root?.Symbols.FirstOrDefault(s => s.Name == name && s.Syntax.Token.Offset <= offset && offset < s.Syntax.Token.EndOffset);
            if (symbol != null) return new(token.Offset, token.Length, $"**{symbol.Name}** — {symbol.Kind}\n\n`{symbol.Path}`");
            return null;
        }
        return null;
    }

    public static IReadOnlyList<CompletionItem> Complete(RuneSourceText source, int offset)
    {
        offset = Math.Clamp(offset, 0, source.Text.Length);
        var tokens = RuneLexer.Tokenize(source).Tokens;
        if (tokens != null && tokens.Any(t => t.Offset <= offset && offset < t.EndOffset &&
            t.Type is (int)RuneLexer.Kind.EmbeddedSource or (int)RuneLexer.Kind.UnclosedSource or (int)RuneLexer.Kind.Comment)) return [];
        var ast = RuneParser.Parse(source).Ast;
        var owner = SyntaxQueries.PathAt(ast, offset).LastOrDefault(n => (RuneSyntaxKind)n.Token.Type is
            RuneSyntaxKind.Shader or RuneSyntaxKind.Module or RuneSyntaxKind.Pass or RuneSyntaxKind.StageBlock or
            RuneSyntaxKind.Properties or RuneSyntaxKind.InstanceProperties or RuneSyntaxKind.RenderTarget);
        string[] labels = (owner is null ? (RuneSyntaxKind?)null : (RuneSyntaxKind)owner.Token.Type) switch
        {
            RuneSyntaxKind.StageBlock => ["Import", "Source"],
            RuneSyntaxKind.Module => ["Import", "Properties", "InstanceProperties", "Bindings", "Source", "Vertex", "Fragment", "Geometry", "Compute"],
            RuneSyntaxKind.Shader => ["Import", "Properties", "Bindings", "RenderTarget", "Pass", "Requires", "Implements", "Dispatch", "Add", "Override", "Replace", "Remove", "Extend"],
            RuneSyntaxKind.Pass => ["Vertex", "Fragment", "Geometry", "Compute", "Draw", "Target", "DepthTest", "DepthWrite", "DepthCompare", "Threads", "Dispatch"],
            RuneSyntaxKind.Properties or RuneSyntaxKind.InstanceProperties => ["Bool", "Int", "UInt", "Float", "Vector2", "Vector3", "Vector4", "Matrix2x2", "Matrix3x3", "Matrix4x4"],
            RuneSyntaxKind.RenderTarget => ["ColorFormats", "DepthFormat", "Samples", "Size", "Scale", "Storage", "External", "ColorNames"],
            _ => ["Shader", "Abstract", "Module"]
        };
        var start = offset;
        while (start > 0 && (char.IsLetterOrDigit(source.Text[start - 1]) || source.Text[start - 1] == '_')) start--;
        var prefix = source.Text[start..offset];
        return labels.Where(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(l => new CompletionItem(l, l, Documentation.GetValueOrDefault(l))).ToArray();
    }
}
