namespace SynLex.LexicalAnalysis;

/// <summary>
/// Правило лексического анализа для распознавания токенов.
/// </summary>
public interface ILexerRule
{
    /// <summary>
    /// Применяет правило к исходному тексту в указанной позиции.
    /// </summary>
    /// <param name="content">Исходный текст для анализа</param>
    /// <param name="position">Текущая позиция в тексте</param>
    /// <param name="context">Контекст лексического анализа для хранения состояния</param>
    /// <returns>Кортеж: (0, null) — нет совпадения; положительный сдвиг и null — пропуск текста; положительный сдвиг и токен — совпадение</returns>
    public (int shift, Token? token) Apply(
        string content, int position, 
        Dictionary<string, object> context
    );
}