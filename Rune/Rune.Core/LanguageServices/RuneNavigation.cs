using SynLex.LanguageServices;
using SynLex.SemanticAnalysis;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using IgdrasilEngine.RuneTooling.Core.Lexer;

namespace IgdrasilEngine.RuneTooling.Core.LanguageServices;

public static class RuneNavigation
{
    public static SymbolLocation? Definition(SymbolIndex index, string path, int offset) => index.Find(path, offset)?.Declaration;
    public static IReadOnlyList<SymbolLocation> References(SymbolIndex index, string path, int offset) =>
        index.Find(path, offset) is { } symbol ? index.References(symbol.Id).Select(r => r.Location).ToArray() : [];
    public static HoverInfo? Hover(SymbolIndex index, string path, int offset)
    {
        var symbol = index.Find(path, offset);
        if (symbol == null) return null;
        var locations = index.References(symbol.Id).Select(r => r.Location).Append(symbol.Declaration);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var location = locations.First(l => comparer.Equals(l.Document, path) && offset >= l.Offset && offset - l.Offset < l.Length);
        return new(location.Offset, location.Length, $"**{symbol.Name}** — {symbol.Id.Kind}\n\n`{symbol.Declaration.Document}`");
    }
    public static IReadOnlyList<CompletionItem> ExpectedLiterals(RuneSourceText source, int offset)
    {
        offset = Math.Clamp(offset, 0, source.Text.Length);
        var start = offset;
        while (start > 0 && (char.IsLetterOrDigit(source.Text[start - 1]) || source.Text[start - 1] == '_')) start--;
        var prefix = source.Text[start..offset];
        return ExpectedLiterals(RuneParser.Parse(source), start, prefix);
    }
    public static IReadOnlyList<CompletionItem> ExpectedLiterals(RuneParseResult parsed, int offset, string prefix = "") =>
        parsed.Recovery.Expected.Where(e => e.Offset == offset && e.Literal != null && e.Literal.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Literal!).Distinct(StringComparer.Ordinal).Select(s => new CompletionItem(s, s)).ToArray();
}
