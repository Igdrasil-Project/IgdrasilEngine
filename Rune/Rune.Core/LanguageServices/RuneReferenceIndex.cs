using IgdrasilEngine.RuneTooling.Core.Syntax;
using SynLex.LanguageServices;
using SynLex.SemanticAnalysis;
using SynLex.SyntacticAnalysis;

namespace IgdrasilEngine.RuneTooling.Core.LanguageServices;

/// <summary>Conservative reference index for Rune declarations and dependency paths.
/// Does not resolve embedded Slang or guess ambiguous inherited symbols.</summary>
public static class RuneReferenceIndex
{
    public static SymbolIndex Build(RuneSemanticResult semantic)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var index = new SymbolIndex(comparer);
        var documents = semantic.Dependencies.ToList();
        if (semantic.Root is { } root) documents.Add(root);
        var headers = new Dictionary<string, Symbol>(comparer);
        foreach (var doc in documents)
        {
            var header = Make(doc.Path, doc.IsModule ? "Module" : "Shader", doc.Name, doc.Syntax);
            if (header != null) { index.Declare(header); headers.Add(doc.Path, header); }
            foreach (var item in doc.Symbols.Where(s => s.Kind != "Dispatch"))
                if (Make(doc.Path, item.Kind, item.Name, item.Syntax) is { } symbol) index.Declare(symbol);
        }
        foreach (var doc in documents)
        {
            foreach (var node in Walk(doc.Syntax))
            {
                var kind = (RuneSyntaxKind)node.Token.Type;
                var name = node.Branches.ElementAtOrDefault(1)?.Token.Content.Trim('"');
                if (string.IsNullOrEmpty(name)) continue;
                if (kind is RuneSyntaxKind.Import or RuneSyntaxKind.Extends)
                {
                    string path;
                    try { path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(doc.Path)!, name.Replace('\\', Path.DirectorySeparatorChar))); }
                    catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { continue; }
                    if (headers.TryGetValue(path, out var target) && target.Id.Kind == (kind == RuneSyntaxKind.Import ? "Module" : "Shader"))
                        Add(target, doc.Path, node, 1);
                }
                else if (kind is RuneSyntaxKind.Implements or RuneSyntaxKind.Dispatch)
                {
                    // Resolve only within the actual inheritance chain, not unrelated imports.
                    var visited = new HashSet<string>(comparer);
                    RuneSemanticDocument? current = doc;
                    while (current != null && visited.Add(current.Path))
                    {
                        var matches = index.Symbols.Where(s => comparer.Equals(s.Id.Document, current.Path) && s.Id.Kind == "Contract" && s.Name == name).ToArray();
                        if (matches.Length != 0) { if (matches.Length == 1) Add(matches[0], doc.Path, node, 1); break; }
                        var parent = current.Syntax.Branches.FirstOrDefault(n => n.Token.Type == (int)RuneSyntaxKind.Extends)?.Branches.ElementAtOrDefault(1)?.Token.Content.Trim('"');
                        if (parent == null) break;
                        try { var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(current.Path)!, parent.Replace('\\', Path.DirectorySeparatorChar))); current = documents.FirstOrDefault(d => !d.IsModule && comparer.Equals(d.Path, path)); }
                        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { break; }
                    }
                }
            }
        }
        return index;
        void Add(Symbol target, string path, AbstractSyntaxTree node, int child)
        {
            var token = node.Branches.ElementAt(child).Token;
            index.Reference(new(target.Id, new(path, token.Offset, token.Length)));
        }
    }
    private static Symbol? Make(string path, string kind, string name, AbstractSyntaxTree node)
    {
        var leaf = node.Branches.ElementAtOrDefault(1);
        if (leaf == null || leaf.Token.Content.Trim('"') != name) return null;
        return new(new(path, leaf.Token.Offset, kind), name, new(path, leaf.Token.Offset, leaf.Token.Length));
    }
    private static IEnumerable<AbstractSyntaxTree> Walk(AbstractSyntaxTree node)
    {
        yield return node;
        foreach (var child in node.Branches) foreach (var nested in Walk(child)) yield return nested;
    }
}
