using System.Text.RegularExpressions;
using SynLex;
using SynLex.LexicalAnalysis;
using SynLex.LexicalAnalysis.Rules;

namespace IgdrasilEngine.RuneTooling.Core.Lexer;

/// <summary>Rune tokenization backed by SynLex, with a legacy tooling adapter.</summary>
public static class RuneLexer
{
    // SynLex token IDs for the future AST parser; independent of RuneTokenKind.
    public enum Kind
    {
        Whitespace, Identifier, Number, Symbol, String, Comment,
        EmbeddedSource, UnclosedSource, UnclosedString, UnclosedComment
    }

    private static readonly Regex ClosingDelimiter = new(
        "^[ \\t]*\"\"\"[ \\t]*(?://[^\\r\\n]*)?\\r?$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly SynLex.LexicalAnalysis.Lexer Lexer = new SynLex.LexicalAnalysis.Lexer()
        .AddRule(new EmbeddedSourceRule())
        .AddRule(new CommentRule())
        .AddRule(new StringRule())
        .AddRule(new PatternRule(@"(?:0[xX][0-9A-Fa-f]+(?:\.[0-9A-Fa-f]*)?(?:[pP][+-]?[0-9]+)?|0[bB][01]+|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)(?:[uUlLhH]|[fF](?:16|32|64)?)*", Kind.Number))
        .AddRule(new PatternRule(@"[\p{L}_][\p{L}\p{Nd}_]*", Kind.Identifier))
        .AddRule(CommonLexerRules.SkipWhitespace())
        .AddRule(new PatternRule(@"[\s\S]", Kind.Symbol));

    private static (int shift, Token? token) Match(
        string text, int start, int end, Kind kind)
    {
        return (end - start, new Token(text[start..end], (int)kind, new TextPosition(0, 0)));
    }

    private sealed class PatternRule(string pattern, Kind kind) : ILexerRule
    {
        private readonly Regex _pattern = new(@"\G(?:" + pattern + ")", RegexOptions.CultureInvariant);

        public (int shift, Token? token) Apply(string content, int position,
            Dictionary<string, object> context)
        {
            var match = _pattern.Match(content, position);
            return match is { Success: true, Length: > 0 }
                ? Match(content, position, position + match.Length, kind)
                : (0, null);
        }
    }

    private sealed class EmbeddedSourceRule : ILexerRule
    {
        public (int shift, Token? token) Apply(string content, int position,
            Dictionary<string, object> context)
        {
            if (!content.AsSpan(position).StartsWith("\"\"\"", StringComparison.Ordinal))
                return (0, null);

            var closing = ClosingDelimiter.Match(content, position + 3);
            return closing.Success
                ? Match(content, position, closing.Index + closing.Length, Kind.EmbeddedSource)
                : Match(content, position, content.Length, Kind.UnclosedSource);
        }
    }

    private sealed class CommentRule : ILexerRule
    {
        public (int shift, Token? token) Apply(string content, int position,
            Dictionary<string, object> context)
        {
            var remaining = content.AsSpan(position);
            if (remaining.StartsWith("//", StringComparison.Ordinal))
            {
                var end = content.IndexOf('\n', position + 2);
                return Match(content, position, end < 0 ? content.Length : end, Kind.Comment);
            }

            if (!remaining.StartsWith("/*", StringComparison.Ordinal))
                return (0, null);

            var closing = content.IndexOf("*/", position + 2, StringComparison.Ordinal);
            return closing < 0
                ? Match(content, position, content.Length, Kind.UnclosedComment)
                : Match(content, position, closing + 2, Kind.Comment);
        }
    }

    private sealed class StringRule : ILexerRule
    {
        public (int shift, Token? token) Apply(string content, int position,
            Dictionary<string, object> context)
        {
            if (content[position] != '"')
                return (0, null);

            var end = position + 1;
            while (end < content.Length && content[end] is not ('\r' or '\n'))
            {
                if (content[end] == '\\' && end + 1 < content.Length &&
                    content[end + 1] is not ('\r' or '\n'))
                {
                    end += 2;
                    continue;
                }

                if (content[end++] == '"')
                    return Match(content, position, end, Kind.String);
            }

            return Match(content, position, end, Kind.UnclosedString);
        }
    }

    public static LexerResult Tokenize(RuneSourceText source) => Lexer.Analyze(source.Text, recover: true);

    public static RuneLexicalResult Scan(RuneSourceText source)
    {
        var result = Tokenize(source);
        var adapter = new LegacyAdapter(source);
        if (result.Tokens is null)
            throw new InvalidOperationException(string.Join(Environment.NewLine, result.Errors));

        foreach (var token in result.Tokens)
        {
            adapter.Append((Kind)token.Type, token.Offset, token.EndOffset);
        }

        foreach (var diagnostic in result.Diagnostics)
            adapter.AppendDiagnostic(diagnostic);

        return adapter.Complete();
    }

    private sealed class LegacyAdapter(RuneSourceText source)
    {
        private readonly List<RuneToken> _tokens = [];
        private readonly List<RuneDiagnostic> _diagnostics = [];
        private readonly Stack<int> _braces = new();

        private void Add(RuneTokenKind kind, int start, int end)
        {
            _tokens.Add(new RuneToken(kind, start, end - start, source.Text[start..end]));
        }

        private void Error(string code, string message, int start, int end)
        {
            _diagnostics.Add(new RuneDiagnostic(code, RuneDiagnosticSeverity.Error, message,
                source.Document, new RuneRange(source.Position(start), source.Position(end))));
        }

        public void AppendDiagnostic(LexerDiagnostic diagnostic)
        {
            Error(diagnostic.Code, diagnostic.Message, diagnostic.Offset, diagnostic.Offset + diagnostic.Length);
        }

        public void Append(Kind kind, int start, int end)
        {
            switch (kind)
            {
                case Kind.Whitespace:
                    return;
                case Kind.Identifier:
                    Add(RuneTokenKind.Identifier, start, end);
                    return;
                case Kind.Number:
                    Add(RuneTokenKind.Number, start, end);
                    return;
                case Kind.UnclosedString:
                    Error("RUNE1003", "Missing closing string quote.", start, end);
                    goto case Kind.String;
                case Kind.String:
                    Add(RuneTokenKind.String, start, end);
                    return;
                case Kind.UnclosedComment:
                    Error("RUNE1002", "Missing closing block comment.", start, start + 2);
                    goto case Kind.Comment;
                case Kind.Comment:
                    Add(RuneTokenKind.Comment, start, end);
                    return;
                case Kind.EmbeddedSource:
                case Kind.UnclosedSource:
                    AppendSource(start, end, kind == Kind.UnclosedSource);
                    return;
                case Kind.Symbol:
                    Add(RuneTokenKind.Symbol, start, end);
                    CheckBrace(start, end);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private void AppendSource(int start, int end, bool unclosed)
        {
            var text = source.Text;
            var bodyStart = start + 3;
            Add(RuneTokenKind.StageDelimiter, start, bodyStart);

            var headerEnd = text.IndexOf('\n', bodyStart);
            if (headerEnd < 0) headerEnd = end;
            headerEnd = Math.Min(headerEnd, end);
            var header = text[bodyStart..headerEnd];
            var headerComment = header.IndexOf("//", StringComparison.Ordinal);
            if (headerComment >= 0 && string.IsNullOrWhiteSpace(header[..headerComment]))
                Add(RuneTokenKind.Comment, bodyStart + headerComment, headerEnd);

            if (unclosed)
            {
                Add(RuneTokenKind.EmbeddedSource, bodyStart, end);
                Error("RUNE1001", "Missing closing triple quote for shader source.", start, bodyStart);
                return;
            }

            var closing = ClosingDelimiter.Match(text, bodyStart);
            Add(RuneTokenKind.EmbeddedSource, bodyStart, closing.Index);
            var quote = closing.Index + closing.Value.IndexOf('"');
            Add(RuneTokenKind.StageDelimiter, quote, quote + 3);
            var comment = closing.Value.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0)
                Add(RuneTokenKind.Comment, closing.Index + comment, end);
        }

        // Compatibility only: move structural validation into the future parser.
        private void CheckBrace(int start, int end)
        {
            if (source.Text[start] == '{')
                _braces.Push(start);
            else if (source.Text[start] == '}')
            {
                if (_braces.Count > 0)
                    _braces.Pop();
                else
                    Error("RUNE1004", "Unexpected closing brace.", start, end);
            }
        }

        public RuneLexicalResult Complete()
        {
            var end = source.Text.Length;
            foreach (var opening in _braces)
            {
                _diagnostics.Add(new RuneDiagnostic("RUNE1005", RuneDiagnosticSeverity.Error,
                    "Missing closing brace.", source.Document,
                    new RuneRange(source.Position(end), source.Position(end)))
                {
                    Related = [new RuneRelatedLocation(source.Document,
                        new RuneRange(source.Position(opening), source.Position(opening + 1)),
                        "Block starts here.")]
                });
            }

            return new RuneLexicalResult(_tokens.AsReadOnly(), _diagnostics.AsReadOnly());
        }
    }

    public static string MaskComments(RuneSourceText source, RuneLexicalResult result)
    {
        var characters = source.Text.ToCharArray();
        foreach (var token in result.Tokens.Where(token => token.Kind == RuneTokenKind.Comment))
        {
            for (var index = token.Offset; index < token.Offset + token.Length; index++)
            {
                if (characters[index] is not ('\r' or '\n'))
                    characters[index] = ' ';
            }
        }
        return new string(characters);
    }
}
