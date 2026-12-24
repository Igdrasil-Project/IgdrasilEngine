namespace SynLex.LexicalAnalysis.Rules;

/// <summary>Consumes the matched source without emitting a token.</summary>
public sealed class SkipLexerRule(ILexerRule inner) : ILexerRule
{
    public (int shift, Token? token) Apply(string content, int position, Dictionary<string, object> context)
    {
        var (shift, _) = inner.Apply(content, position, context);
        return (shift, null);
    }
}
