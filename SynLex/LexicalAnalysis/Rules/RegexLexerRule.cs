using System.Text.RegularExpressions;

namespace SynLex.LexicalAnalysis.Rules;

/// <summary>
/// Правило лексера для регулярных выражений
/// Применяет регулярное выражение к началу текста с текущей позиции
/// и создает токен при совпадении
/// </summary>
public class RegexLexerRule : ILexerRule
{
    private readonly Regex _regex;
    private readonly int _tokenType;

    /// <summary>
    /// Создаёт правило лексера на основе регулярного выражения
    /// </summary>
    /// <param name="pattern">Паттерн регулярного выражения (без якоря ^)</param>
    /// <param name="tokenType">Тип создаваемого токена</param>
    public RegexLexerRule(string pattern, int tokenType)
    {
        _regex = new Regex(@"\G(" + pattern + ")", RegexOptions.Compiled);
        _tokenType = tokenType;
    }

    /// <summary>
    /// Применяет правило к тексту на заданной позиции
    /// </summary>
    /// <param name="content">Исходный текст</param>
    /// <param name="position">Текущая позиция в тексте</param>
    /// <param name="context">Контекст лексера</param>
    /// <returns>Кортеж: сдвиг позиции и созданный токен (или null если правило не применимо)</returns>
    public (int shift, Token? token) Apply(string content, int position, Dictionary<string, object> context)
    {
        if (position >= content.Length)
            return (0, null);

        var match = _regex.Match(content, position);
        if (!match.Success || match.Length == 0)
            return (0, null);

        var matchedText = match.Groups[1].Value;
        var token = new Token(matchedText, _tokenType, new TextPosition(1, position + 1));
        return (matchedText.Length, token);
    }
}