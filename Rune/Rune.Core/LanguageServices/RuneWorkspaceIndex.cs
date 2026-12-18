using SynLex.SemanticAnalysis;
using SynLex.LanguageServices;

namespace IgdrasilEngine.RuneTooling.Core.LanguageServices;

/// <summary>Project-wide snapshot assembled from explicitly supplied root documents.</summary>
public sealed class RuneWorkspaceIndex
{
    public SymbolIndex Index { get; }
    private RuneWorkspaceIndex(SymbolIndex index) => Index = index;

    public static RuneWorkspaceIndex Build(RuneWorkspace workspace, IEnumerable<string> roots)
    {
        var paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var indexes = roots.Select(Path.GetFullPath).Distinct(paths)
            .Select(path => workspace.Analyze(path).Symbols).ToArray();
        var result = new SymbolIndex(paths);
        var symbols = indexes.SelectMany(i => i.Symbols).GroupBy(s => s.Id).Select(g => g.First()).ToArray();
        foreach (var symbol in symbols) result.Declare(symbol);
        foreach (var index in indexes)
            foreach (var symbol in index.Symbols)
                foreach (var reference in index.References(symbol.Id)) result.Reference(reference);
        return new(result);
    }

    public IReadOnlyList<Symbol> Search(string query) => Index.Symbols
        .Where(s => s.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
        .OrderBy(s => s.Name, StringComparer.Ordinal).ThenBy(s => s.Id.Document, StringComparer.Ordinal)
        .ThenBy(s => s.Id.Offset).ToArray();

    public IReadOnlyList<SymbolLocation> References(string path, int offset) =>
        RuneNavigation.References(Index, Path.GetFullPath(path), offset);
}
