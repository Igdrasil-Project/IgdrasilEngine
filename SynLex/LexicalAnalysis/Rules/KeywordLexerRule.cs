using System.Text.RegularExpressions;

namespace SynLex.LexicalAnalysis.Rules;

/// <summary>
/// Правило лексера для ключевых слов (проверяет границы слов)
/// Проверяет совпадение с набором ключевых слов, учитывая границы слов
/// </summary>
public class KeywordLexerRule : ILexerRule
{
    private readonly HashSet<string> _keywords;
    private readonly int _tokenType;
    private readonly Regex _wordBoundary;

    /// <summary>
    /// Создаёт правило лексера для ключевых слов
    /// </summary>
    /// <param name="keywords">Массив ключевых слов для поиска</param>
    /// <param name="tokenType">Тип создаваемого токена</param>
    public KeywordLexerRule(string[] keywords, int tokenType)
    {
        _keywords = new HashSet<string>(keywords);
        _tokenType = tokenType;
        
        // Создаём регулярное выражение для поиска слов
        var pattern = string.Join("|", keywords.Select(Regex.Escape));
        _wordBoundary = new Regex($@"\G({pattern})\b", RegexOptions.Compiled);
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

        var match = _wordBoundary.Match(content, position);
        if (!match.Success || match.Length == 0)
            return (0, null);

        var matchedText = match.Groups[1].Value;
        var token = new Token(matchedText, _tokenType, new TextPosition(1, position + 1));
        return (matchedText.Length, token);
    }
}