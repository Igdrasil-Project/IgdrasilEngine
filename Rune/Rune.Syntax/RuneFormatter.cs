using System.Text;
using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.RuneTooling.Syntax;

/// <summary>Formats the Rune envelope while preserving every embedded Slang body and multiline comment.</summary>
public static class RuneFormatter
{
    /// <summary>Creates a whole-document edit, or no edits for unchanged or syntactically incomplete input.</summary>
    public static IReadOnlyList<RuneTextEdit> Format(RuneSyntaxResult syntax, int tabSize = 4, bool insertSpaces = true)
    {
        if (syntax.Diagnostics.Any(item => item.Severity == RuneDiagnosticSeverity.Error)) return [];
        var source = syntax.Source;
        var unit = insertSpaces ? new string(' ', Math.Clamp(tabSize, 1, 16)) : "\t";
        var output = new StringBuilder();
        var depth = 0;
        var tokens = syntax.Lexical.Tokens;
        for (var line = 0; line < source.LineCount; line++)
        {
            var start = source.Offset(new(line, 0));
            var original = source.Line(line);
            var end = start + original.Length;
            var newlineEnd = line + 1 < source.LineCount ? source.Offset(new(line + 1, 0)) : end;
            var opaque = tokens.Any(token => token.Kind is RuneTokenKind.EmbeddedSource or RuneTokenKind.Comment && token.Offset < start && token.Offset + token.Length > start);
            var lineTokens = tokens.Where(token => token.Offset >= start && token.Offset < end && token.Kind != RuneTokenKind.EmbeddedSource).ToArray();
            if (opaque) output.Append(original);
            else if (lineTokens.Length > 0)
            {
                var indent = Math.Max(0, depth - (lineTokens[0].Text == "}" ? 1 : 0));
                output.Append(string.Concat(Enumerable.Repeat(unit, indent)));
                var cursor = lineTokens[0].Offset;
                RuneToken? previous = null;
                foreach (var token in lineTokens)
                {
                    if (previous is not null && (token.Offset > cursor || token.Text == "=" || previous.Text == "=")) output.Append(' ');
                    output.Append(source.Text[token.Offset..Math.Min(end, token.Offset + token.Length)]);
                    cursor = token.Offset + token.Length;
                    previous = token;
                    if (cursor > end) break; // Multiline comment: keep the rest verbatim on following lines.
                }
            }
            depth += lineTokens.Count(token => token.Kind == RuneTokenKind.Symbol && token.Text == "{") - lineTokens.Count(token => token.Kind == RuneTokenKind.Symbol && token.Text == "}");
            depth = Math.Max(0, depth);
            output.Append(source.Text[end..newlineEnd]);
        }
        var formatted = output.ToString();
        return formatted == source.Text ? [] : [new(new(new(0, 0), source.Position(source.Text.Length)), formatted)];
    }
}
