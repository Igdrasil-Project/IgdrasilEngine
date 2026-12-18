using IgdrasilEngine.RuneTooling.Core.LanguageServices;

namespace IgdrasilEngine.RuneTooling.Syntax;

/// <summary>Temporary adapter for runtime-aware editor services.</summary>
public static class RuneSymbolProvider
{
    public static IReadOnlyList<RuneDocumentSymbol> GetSymbols(RuneEditorSnapshot syntax)
        => RuneAstOutline.Build(syntax.Source, syntax.Parsed).Select(Convert).ToArray();

    private static RuneDocumentSymbol Convert(RuneOutlineNode node)
    {
        var result = new RuneDocumentSymbol(node.Name, node.Category, node.Kind, node.Range, node.SelectionRange);
        result.Children.AddRange(node.Children.Select(Convert));
        return result;
    }

    public static IEnumerable<RuneDocumentSymbol> Flatten(IEnumerable<RuneDocumentSymbol> symbols)
    {
        foreach (var symbol in symbols)
        {
            yield return symbol;
            foreach (var child in Flatten(symbol.Children)) yield return child;
        }
    }
}
