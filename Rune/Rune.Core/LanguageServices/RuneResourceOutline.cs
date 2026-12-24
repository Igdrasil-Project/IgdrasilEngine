using IgdrasilEngine.RuneTooling.Core.Syntax;
using SynLex.SyntacticAnalysis;
using Kind = IgdrasilEngine.RuneTooling.Core.Lexer.RuneLexer.Kind;

namespace IgdrasilEngine.RuneTooling.Core.LanguageServices;

public sealed record RuneAttachmentName(string Target, string Name, RuneRange Range);

/// <summary>Local attachment declarations and unambiguous InputTexture references from the AST.</summary>
public static class RuneResourceOutline
{
    public static IReadOnlyList<RuneAttachmentName> Attachments(RuneSourceText source, RuneParseResult parsed)
    {
        var result = new List<RuneAttachmentName>();
        foreach (var target in Walk(parsed.Ast).Where(n => Is(n, RuneSyntaxKind.RenderTarget)))
        {
            var name = target.Branches.ElementAtOrDefault(1)?.Token;
            if (name is not { Type: (int)Kind.String }) continue;
            result.AddRange(
                from directive in target.Branches
                    .Where(n => 
                        Is(n, RuneSyntaxKind.Directive) 
                        && Text(n, 0) == "ColorNames") 
                from leaf in directive.Branches
                    .Skip(1)
                    .Where(n => n.Token.Type == (int)Kind.Identifier)
                select new RuneAttachmentName(
                    name.Value.Content.Trim('"'), 
                    leaf.Token.Content, 
                    Range(source, leaf)));
        }
        return result;
    }

    public static RuneAttachmentName? AttachmentAt(RuneSourceText source, RuneParseResult parsed, RunePosition position)
    {
        var names = Attachments(source, parsed);
        var local = names.Where(n => Contains(n.Range, position)).ToArray();
        if (local.Length == 1) return local[0];
        foreach (var pass in Walk(parsed.Ast).Where(n => Is(n, RuneSyntaxKind.Pass)))
            foreach (var directive in pass.Branches.Where(n => Is(n, RuneSyntaxKind.Directive) && Text(n, 0) == "InputTexture"))
            {
                var leaf = directive.Branches.ElementAtOrDefault(3);
                if (leaf == null || !Contains(Range(source, leaf), position)) continue;
                var matches = names.Where(n => n.Target == Text(directive, 2).Trim('"') && n.Name == leaf.Token.Content).ToArray();
                if (matches.Length == 1) return matches[0];
            }
        return null;
    }

    private static bool Is(AbstractSyntaxTree node, RuneSyntaxKind kind) => node.Token.Type == (int)kind;
    private static string Text(AbstractSyntaxTree node, int index) => node.Branches.ElementAtOrDefault(index)?.Token.Content ?? "";
    private static RuneRange Range(RuneSourceText source, AbstractSyntaxTree node) => new(source.Position(node.Token.Offset), source.Position(node.Token.EndOffset));
    private static bool Contains(RuneRange range, RunePosition p) =>
        (p.Line > range.Start.Line || p.Line == range.Start.Line && p.Character >= range.Start.Character) &&
        (p.Line < range.End.Line || p.Line == range.End.Line && p.Character < range.End.Character);
    private static IEnumerable<AbstractSyntaxTree> Walk(AbstractSyntaxTree node)
    {
        yield return node;
        foreach (var child in node.Branches)
            foreach (var nested in Walk(child)) yield return nested;
    }
}
