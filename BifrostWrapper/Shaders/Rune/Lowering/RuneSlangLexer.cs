namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;

/// <summary>Small Slang-shaped lexer used by semantic property rewrites; comments and whitespace stay source gaps.</summary>
internal static class RuneSlangLexer
{
    private static readonly string[] Operators =
    [
        ">>=", "<<=", "...", "::", "->", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=",
        "==", "!=", "<=", ">=", "&&", "||", "<<", ">>", "**", "??", "?.", "=>"
    ];

    internal static List<RuneSlangToken> Tokenize(string source)
    {
        var tokens = new List<RuneSlangToken>();
        var index = 0;
        var lineStart = true;
        while (index < source.Length)
        {
            var current = source[index];
            if (char.IsWhiteSpace(current))
            {
                if (current is '\n' or '\r') lineStart = true;
                index++;
                continue;
            }
            if (current == '\uFEFF')
            {
                index++;
                continue;
            }
            if (current == '/' && index + 1 < source.Length && source[index + 1] == '/')
            {
                index += 2;
                while (index < source.Length && source[index] != '\n') index++;
                if (index < source.Length) index++;
                lineStart = true;
                continue;
            }
            if (current == '/' && index + 1 < source.Length && source[index + 1] == '*')
            {
                index += 2;
                while (index + 1 < source.Length && !(source[index] == '*' && source[index + 1] == '/'))
                {
                    if (source[index] == '\n') lineStart = true;
                    index++;
                }
                index = Math.Min(source.Length, index + 2);
                continue;
            }
            if (current == '#' && lineStart)
            {
                var start = index;
                index++;
                while (index < source.Length)
                {
                    if (source[index] == '\\' && index + 1 < source.Length && source[index + 1] == '\n') { index += 2; continue; }
                    if (source[index] == '\\' && index + 2 < source.Length && source[index + 1] == '\r' && source[index + 2] == '\n') { index += 3; continue; }
                    if (source[index] == '\n' || source[index] == '\r') break;
                    index++;
                }
                tokens.Add(new(RuneSlangTokenKind.Directive, source[start..index], start, index));
                lineStart = true;
                continue;
            }
            lineStart = false;
            if (IsIdentifierStart(current))
            {
                var start = index++;
                while (index < source.Length && IsIdentifierPart(source[index])) index++;
                tokens.Add(new(RuneSlangTokenKind.Identifier, source[start..index], start, index));
                continue;
            }
            if (char.IsDigit(current) || (current == '.' && index + 1 < source.Length && char.IsDigit(source[index + 1])))
            {
                var start = index;
                if (current == '0' && index + 1 < source.Length && (source[index + 1] == 'x' || source[index + 1] == 'X'))
                {
                    index += 2;
                    while (index < source.Length && Uri.IsHexDigit(source[index])) index++;
                    while (index < source.Length && IsNumericSuffix(source[index])) index++;
                }
                else
                {
                    while (index < source.Length && char.IsDigit(source[index])) index++;
                    if (index < source.Length && source[index] == '.' && !(index + 1 < source.Length && source[index + 1] == '.'))
                    {
                        index++;
                        while (index < source.Length && char.IsDigit(source[index])) index++;
                    }
                    if (index < source.Length && (source[index] == 'e' || source[index] == 'E'))
                    {
                        var exponent = index++;
                        if (index < source.Length && (source[index] == '+' || source[index] == '-')) index++;
                        if (index < source.Length && char.IsDigit(source[index]))
                        {
                            while (index < source.Length && char.IsDigit(source[index])) index++;
                        }
                        else index = exponent;
                    }
                    while (index < source.Length && IsNumericSuffix(source[index])) index++;
                }
                tokens.Add(new(RuneSlangTokenKind.Number, source[start..index], start, index));
                continue;
            }
            if (current == '"' || current == '\'')
            {
                var start = index;
                var quote = current;
                if (quote == '"' && index + 2 < source.Length && source[index + 1] == '"' && source[index + 2] == '"')
                {
                    index += 3;
                    while (index + 2 < source.Length && !(source[index] == '"' && source[index + 1] == '"' && source[index + 2] == '"')) index++;
                    index = index + 2 < source.Length ? index + 3 : source.Length;
                }
                else
                {
                    index++;
                    while (index < source.Length && source[index] != quote)
                    {
                        if (source[index] == '\\' && index + 1 < source.Length) index += 2;
                        else index++;
                    }
                    if (index < source.Length) index++;
                }
                tokens.Add(new(RuneSlangTokenKind.String, source[start..index], start, index));
                continue;
            }
            var operatorStart = index;
            var matched = false;
            foreach (var candidate in Operators)
            {
                if (index + candidate.Length <= source.Length && string.CompareOrdinal(source, index, candidate, 0, candidate.Length) == 0)
                {
                    index += candidate.Length;
                    tokens.Add(new(RuneSlangTokenKind.Punctuation, candidate, operatorStart, index));
                    matched = true;
                    break;
                }
            }
            if (matched) continue;
            index++;
            tokens.Add(new(RuneSlangTokenKind.Punctuation, source[operatorStart..index], operatorStart, index));
        }
        return tokens;
    }

    private static bool IsIdentifierStart(char value) => char.IsLetter(value) || value == '_';
    private static bool IsIdentifierPart(char value) => char.IsLetterOrDigit(value) || value == '_';
    private static bool IsNumericSuffix(char value) => value is 'u' or 'U' or 'l' or 'L' or 'f' or 'F' or 'h' or 'H';
}
