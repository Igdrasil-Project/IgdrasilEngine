using IgdrasilEngine.RuneTooling.Core.Syntax;
using SynLex.SyntacticAnalysis;
using Kind = IgdrasilEngine.RuneTooling.Core.Lexer.RuneLexer.Kind;

namespace IgdrasilEngine.RuneTooling.Core.LanguageServices;

public sealed record RuneOutlineNode(string Name, string Category, int Kind, RuneRange Range,
    RuneRange SelectionRange, IReadOnlyList<RuneOutlineNode> Children);

/// <summary>Structural outline of an existing AST; never reparses source.</summary>
public static class RuneAstOutline
{
    public static IReadOnlyList<RuneOutlineNode> Build(RuneSourceText source, RuneParseResult parsed)
        => Walk(parsed.Ast, source).ToArray();

    private static IEnumerable<RuneOutlineNode> Walk(AbstractSyntaxTree node, RuneSourceText source)
    {
        var kind = (RuneSyntaxKind)node.Token.Type;
        var parts = node.Branches.ToArray();
        var first = parts.FirstOrDefault()?.Token ?? node.Token;
        var category = kind switch
        {
            RuneSyntaxKind.Shader or RuneSyntaxKind.Module or RuneSyntaxKind.Pass or
            RuneSyntaxKind.RenderTarget or RuneSyntaxKind.Properties or RuneSyntaxKind.InstanceProperties or
            RuneSyntaxKind.Bindings or RuneSyntaxKind.Property => kind.ToString(),
            RuneSyntaxKind.Stage or RuneSyntaxKind.StageBlock => "Stage",
            RuneSyntaxKind.Directive when first.Content is "Stencil" or "Front" or "Back" => first.Content,
            _ => null
        };
        var children = parts.SelectMany(part => Walk(part, source)).ToArray();
        if (category is null)
        {
            foreach (var child in children) yield return child;
            yield break;
        }
        // Source inside a specialized stage is its body, not another stage.
        if (kind == RuneSyntaxKind.StageBlock)
            children = children.Where(child => child.Category != "Stage" || child.Name != "Source").ToArray();
        var selection = first;
        if (parts.Length > 1 && ((kind is RuneSyntaxKind.Shader or RuneSyntaxKind.Module or RuneSyntaxKind.Pass or RuneSyntaxKind.RenderTarget)
            && parts[1].Token.Type == (int)Kind.String || kind == RuneSyntaxKind.Property && parts[1].Token.Type == (int)Kind.Identifier))
            selection = parts[1].Token;
        RuneRange Range(int offset, int length) => new(source.Position(Math.Clamp(offset, 0, source.Text.Length)),
            source.Position((int)Math.Clamp((long)offset + length, 0, source.Text.Length)));
        var symbolKind = category switch { "Shader" => 5, "Module" => 2, "Pass" => 6, "RenderTarget" => 19,
            "Property" => 7, "Stage" => 12, _ => 3 };
        yield return new(selection.Content.Trim('"'), category, symbolKind,
            Range(node.Token.Offset, node.Token.Length), Range(selection.Offset, selection.Length), children);
    }
}
