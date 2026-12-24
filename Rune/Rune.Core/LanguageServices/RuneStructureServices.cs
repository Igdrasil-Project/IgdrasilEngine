using System.Text;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using IgdrasilEngine.RuneTooling.Core.Lexer;
using SynLex.SyntacticAnalysis;
using Kind = IgdrasilEngine.RuneTooling.Core.Lexer.RuneLexer.Kind;

namespace IgdrasilEngine.RuneTooling.Core.LanguageServices;

public sealed record RuneStructureSymbol(string Name, int Kind, RuneRange Range, RuneRange SelectionRange, IReadOnlyList<RuneStructureSymbol> Children);

public static class RuneStructureServices
{
    public static IReadOnlyList<RuneStructureSymbol> Symbols(RuneSourceText source) => Walk(RuneParser.Parse(source).Ast, source).ToArray();

    private static IEnumerable<RuneStructureSymbol> Walk(AbstractSyntaxTree node, RuneSourceText source) => WalkImpl(node, source);
    private static IEnumerable<RuneStructureSymbol> WalkImpl(AbstractSyntaxTree node, RuneSourceText source)
    {
        var children = node.Branches.SelectMany(n => WalkImpl(n, source)).ToArray();
        var kind = (RuneSyntaxKind)node.Token.Type;
        var category = kind switch {
            RuneSyntaxKind.Shader or RuneSyntaxKind.Module => 3,
            RuneSyntaxKind.Pass or RuneSyntaxKind.Stage or RuneSyntaxKind.StageBlock => 12,
            RuneSyntaxKind.Property => 7, RuneSyntaxKind.Binding => 13,
            RuneSyntaxKind.Requires => 11, RuneSyntaxKind.RenderTarget => 19,
            RuneSyntaxKind.Properties or RuneSyntaxKind.InstanceProperties or RuneSyntaxKind.Bindings => 3,
            _ => 0 };
        if (category == 0) { foreach (var child in children) yield return child; yield break; }
        var named = kind is RuneSyntaxKind.Shader or RuneSyntaxKind.Module or RuneSyntaxKind.Pass or RuneSyntaxKind.Property or RuneSyntaxKind.Binding or RuneSyntaxKind.Requires or RuneSyntaxKind.RenderTarget;
        var leaves = node.Branches.ToArray();
        var selection = named && leaves.Length > 1 && leaves[1].Token.Type is (int)Kind.String or (int)Kind.Identifier ? leaves[1].Token : leaves.FirstOrDefault()?.Token ?? node.Token;
        RuneRange Range(int offset, int length) => new(source.Position(offset), source.Position(offset + length));
        yield return new(selection.Content.Trim('"'), category, Range(node.Token.Offset,node.Token.Length), Range(selection.Offset,selection.Length),children);
    }

    // Indentation only: never rewrite token contents or intra-line spacing.
    public static IReadOnlyList<RuneTextEdit> Format(RuneSourceText source, int tabSize, bool spaces)
    {
        if (!RuneParser.Parse(source).IsSuccess) return [];
        var tokens = (RuneLexer.Tokenize(source).Tokens ?? []).Where(t => t.Type != (int)Kind.Whitespace).ToArray();
        var unit = spaces ? new string(' ', Math.Clamp(tabSize,1,16)) : "\t";
        var output = new StringBuilder();
        int depth = 0, cursor = 0;
        for (int line = 0; line < source.LineCount; line++)
        {
            int start = source.Offset(new(line,0));
            int end = start + source.Line(line).Length;
            int next = line + 1 < source.LineCount ? source.Offset(new(line+1,0)) : source.Text.Length;
            while (cursor < tokens.Length && tokens[cursor].EndOffset <= start) cursor++;
            bool opaque = cursor < tokens.Length && tokens[cursor].Offset < start && tokens[cursor].EndOffset > start;
            int i = cursor;
            while (i < tokens.Length && tokens[i].Offset < start) i++;
            int j = i;
            while (j < tokens.Length && tokens[j].Offset < end) j++;
            var original = source.Text[start..end];
            if (!opaque && i < j)
            {
                int closing = 0;
                while (i + closing < j && tokens[i+closing].Type == (int)Kind.Symbol && tokens[i+closing].Content == "}") closing++;
                output.Append(string.Concat(Enumerable.Repeat(unit,Math.Max(0,depth-closing))));
                output.Append(original.TrimStart(' ','\t'));
            }
            else output.Append(original);
            for (; i < j; i++) if (tokens[i].Type == (int)Kind.Symbol)
                depth = Math.Max(0, depth + (tokens[i].Content == "{" ? 1 : tokens[i].Content == "}" ? -1 : 0));
            output.Append(source.Text[end..next]);
        }
        var text = output.ToString();
        if (text == source.Text || !RuneParser.Parse(new RuneSourceText(source.Document,text)).IsSuccess) return [];
        return [new(new(new(0,0),source.Position(source.Text.Length)),text)];
    }
}
