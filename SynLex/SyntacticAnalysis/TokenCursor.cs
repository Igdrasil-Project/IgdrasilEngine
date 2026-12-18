namespace SynLex.SyntacticAnalysis;

/// <summary>Cursor for deterministic recursive-descent grammars.</summary>
public sealed class TokenCursor(IReadOnlyList<Token> tokens)
{
    public int Position { get; private set; }
    public bool AtEnd => Position == tokens.Count;
    public Token? Peek(int lookahead = 0)
    {
        if (lookahead < 0) throw new ArgumentOutOfRangeException(nameof(lookahead));
        return lookahead < tokens.Count - Position ? tokens[Position + lookahead] : null;
    }

    public Token Read()
    {
        if (AtEnd) throw new InvalidOperationException("End of token stream.");
        return tokens[Position++];
    }

    public bool Match(string content)
    {
        if (Peek()?.Content != content) return false;
        Read();
        return true;
    }

    public int Mark() => Position;

    public void Restore(int position)
    {
        if (position < 0 || position > tokens.Count)
            throw new ArgumentOutOfRangeException(nameof(position));
        Position = position;
    }
}
