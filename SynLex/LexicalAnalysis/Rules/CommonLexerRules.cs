namespace SynLex.LexicalAnalysis.Rules;

/// <summary>
/// Коллекция базовых правил лексера для распространённых токенов
/// </summary>
public static class CommonLexerRules
{
    public static ILexerRule SkipWhitespace() => new SkipLexerRule(new RegexLexerRule(@"\s+", 0));

    public static ILexerRule Identifier(int tokenType) =>
        new RegexLexerRule(@"[a-zA-Z_][a-zA-Z0-9_]*", tokenType);

    public static ILexerRule Integer(int tokenType) =>
        new RegexLexerRule(@"\d+", tokenType);

    public static ILexerRule Float(int tokenType) =>
        new RegexLexerRule(@"(\d+\.\d*|\d*\.\d+|\d+)([eE][+-]?\d+)?", tokenType);

    /// <summary>
    /// Правило для строковых литералов в двойных кавычках
    /// Поддерживает escape-последовательности: \", \\, \n, \t
    /// </summary>
    public static ILexerRule DoubleQuotedString(int tokenType) =>
        new RegexLexerRule(@"""(?:[^""\\]|\\.)*""", tokenType);

    /// <summary>
    /// Правило для строковых литералов в одинарных кавычках
    /// </summary>
    public static ILexerRule SingleQuotedString(int tokenType) =>
        new RegexLexerRule(@"'(?:[^'\\]|\\.)*'", tokenType);

    /// <summary>
    /// Правило для однострочных комментариев (//...)
    /// </summary>
    public static ILexerRule SingleLineComment(int tokenType) =>
        new RegexLexerRule(@"//[^\r\n]*", tokenType);

    /// <summary>
    /// Правило для многострочных комментариев (/* ... */)
    /// </summary>
    public static ILexerRule MultiLineComment(int tokenType) =>
        new RegexLexerRule(@"/\*(?:[^*]|\*(?!/))*\*/", tokenType);

    /// <summary>
    /// Правило для пробельных символов (пробел, табуляция)
    /// </summary>
    public static ILexerRule Whitespace(int tokenType) =>
        new SimpleSublineLexerRule(new[] { " ", "\t" }, tokenType);

    /// <summary>
    /// Правило для переводов строк (\n, \r\n)
    /// </summary>
    public static ILexerRule Newline(int tokenType) =>
        new RegexLexerRule(@"\r?\n", tokenType);

    /// <summary>
    /// Правило для шестнадцатеричных чисел (0x1A3F)
    /// </summary>
    public static ILexerRule HexInteger(int tokenType) =>
        new RegexLexerRule(@"0[xX][0-9a-fA-F]+", tokenType);

    /// <summary>
    /// Правило для двоичных чисел (0b1010)
    /// </summary>
    public static ILexerRule BinaryInteger(int tokenType) =>
        new RegexLexerRule(@"0[bB][01]+", tokenType);

    /// <summary>
    /// Правило для ключевых слов
    /// </summary>
    public static ILexerRule Keyword(string[] keywords, int tokenType) =>
        new KeywordLexerRule(keywords, tokenType);

    /// <summary>
    /// Правило для операторов
    /// </summary>
    public static ILexerRule Operators(string[] operators, int tokenType) =>
        new SimpleSublineLexerRule(operators, tokenType);
}