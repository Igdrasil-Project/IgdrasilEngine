namespace SynLex.LexicalAnalysis;

/// <summary>Applies lexical rules in registration order.</summary>
public class Lexer
{
    private readonly List<ILexerRule> _rules = [];

    public Lexer AddRule(ILexerRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        _rules.Add(rule);
        return this;
    }

    // Preserve the original fail-fast API.
    public LexerResult Analyze(string content) => Analyze(content, recover: false);

    /// <summary>In recovery mode, retains tokens and skips unmatched UTF-16 code units.</summary>
    public LexerResult Analyze(string content, bool recover)
    {
        ArgumentNullException.ThrowIfNull(content);
        var tokens = new List<Token>();
        var errors = new List<string>();
        var diagnostics = new List<LexerDiagnostic>();
        var context = new Dictionary<string, object>();
        var position = 0;
        var line = 1;
        var column = 1;

        while (position < content.Length)
        {
            var consumed = 0;
            foreach (var rule in _rules)
            {
                var (shift, token) = rule.Apply(content, position, context);
                if (shift < 0 || shift > content.Length - position || (shift == 0 && token.HasValue))
                    throw new InvalidOperationException($"Invalid shift {shift} from {rule.GetType().Name} at {position}.");
                if (shift == 0)
                    continue;

                if (token is { } value)
                {
                    tokens.Add(new Token(value.Content, value.Type, new TextPosition(line, column))
                    {
                        Offset = position,
                        Length = shift
                    });
                }
                consumed = shift;
                break;
            }

            if (consumed == 0)
            {
                var message = $"No rule matched at position {position} ({line}:{column}).";
                errors.Add(message);
                diagnostics.Add(new LexerDiagnostic("LEX001", message, position, 1, new TextPosition(line, column)));
                if (!recover)
                    return new LexerResult(null, errors) { Diagnostics = diagnostics.AsReadOnly() };
                consumed = 1;
            }

            Advance(content.AsSpan(position, consumed), ref line, ref column);
            position += consumed;
        }

        return new LexerResult(tokens, errors) { Diagnostics = diagnostics.AsReadOnly() };
    }

    private static void Advance(ReadOnlySpan<char> text, ref int line, ref int column)
    {
        foreach (var character in text)
        {
            if (character == '\n')
            {
                line++;
                column = 1;
            }
            else
            {
                column++;
            }
        }
    }
}

public sealed record LexerDiagnostic(string Code, string Message, int Offset, int Length, TextPosition Position);

public record LexerResult(List<Token>? Tokens, List<string> Errors)
{
    public IReadOnlyList<LexerDiagnostic> Diagnostics { get; init; } = [];
    public bool IsSuccess => Tokens != null && Errors.Count == 0;
}
