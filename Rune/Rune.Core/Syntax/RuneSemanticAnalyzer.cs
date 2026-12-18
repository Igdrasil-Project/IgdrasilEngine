using IgdrasilEngine.RuneTooling.Core.Lexer;
using SynLex.SyntacticAnalysis;

namespace IgdrasilEngine.RuneTooling.Core.Syntax;

public sealed record RuneSemanticDiagnostic(string Code, string Message, string Path, int Offset, int Length);
public sealed record RuneSymbol(string Kind, string Name, string Path, AbstractSyntaxTree Syntax);
public sealed record RuneSemanticDocument(string Path, string Name, bool IsModule, bool IsAbstract,
    AbstractSyntaxTree Syntax, IReadOnlyList<RuneSymbol> Symbols);
public sealed record RuneSemanticResult(RuneSemanticDocument? Root,
    IReadOnlyList<RuneSemanticDocument> Dependencies, IReadOnlyList<RuneSemanticDiagnostic> Diagnostics)
{
    public bool IsSuccess => Root != null && Diagnostics.Count == 0;
}

/// <summary>Resolves source dependencies and builds local symbol tables without GPU compilation.</summary>
public sealed class RuneSemanticAnalyzer
{
    private readonly Func<string, RuneSourceText> _load;
    private readonly Func<RuneSourceText, RuneParseResult> _parse;
    private readonly Dictionary<string, RuneSemanticDocument> _documents;
    private readonly HashSet<string> _active;
    private readonly List<RuneSemanticDocument> _ordered = [];
    private readonly List<RuneSemanticDiagnostic> _diagnostics = [];

    private RuneSemanticAnalyzer(Func<string, RuneSourceText> load, StringComparer comparer, Func<RuneSourceText, RuneParseResult>? parse)
    {
        _load = load;
        _parse = parse ?? RuneParser.Parse;
        _documents = new Dictionary<string, RuneSemanticDocument>(comparer);
        _active = new HashSet<string>(comparer);
    }

    public static RuneSemanticResult Analyze(string path, RuneSourceText source,
        Func<string, RuneSourceText> load, StringComparer? pathComparer = null, Func<RuneSourceText, RuneParseResult>? parse = null)
    {
        var analyzer = new RuneSemanticAnalyzer(load, pathComparer ??
            (OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal), parse);
        var root = analyzer.Visit(Path.GetFullPath(path), source);
        return new RuneSemanticResult(root, analyzer._ordered.Where(d => !ReferenceEquals(d, root)).ToArray(),
            analyzer._diagnostics.ToArray());
    }

    private static bool Is(AbstractSyntaxTree node, RuneSyntaxKind kind) => node.Token.Type == (int)kind;
    private static string? StringAt(AbstractSyntaxTree node, int index)
    {
        var token = node.Branches.ElementAtOrDefault(index)?.Token;
        if (token is not { Type: (int)RuneLexer.Kind.String }) return null;
        var text = token.Value.Content;
        // Rune paths use literal backslashes; do not apply C# escape decoding.
        return text.Length >= 2 ? text[1..^1] : null;
    }

    private void Error(string code, string message, string path, AbstractSyntaxTree node) =>
        _diagnostics.Add(new RuneSemanticDiagnostic(code, message, path, node.Token.Offset, node.Token.Length));

    private RuneSemanticDocument? Visit(string path, RuneSourceText source)
    {
        if (_documents.TryGetValue(path, out var cached)) return cached;
        _active.Add(path);
        try
        {
            var parsed = _parse(source);
            foreach (var diagnostic in parsed.Diagnostics)
                _diagnostics.Add(new RuneSemanticDiagnostic(diagnostic.Code, diagnostic.Message, path, diagnostic.Offset, diagnostic.Length));
            var declaration = parsed.Ast.Branches.FirstOrDefault(n => Is(n, RuneSyntaxKind.Shader) || Is(n, RuneSyntaxKind.Module));
            if (declaration == null) return null;
            var name = StringAt(declaration, 1);
            if (name == null) return null;
            var module = Is(declaration, RuneSyntaxKind.Module);
            var isAbstract = parsed.Ast.Branches.Any(n => n.Token.Content == "Abstract");
            var symbols = CollectSymbols(path, declaration);
            foreach (var dependency in Dependencies(declaration))
                ResolveDependency(path, dependency);
            var document = new RuneSemanticDocument(path, name, module, isAbstract, declaration, symbols);
            _documents.Add(path, document);
            _ordered.Add(document);
            return document;
        }
        finally { _active.Remove(path); }
    }

    private static IEnumerable<AbstractSyntaxTree> Dependencies(AbstractSyntaxTree node)
    {
        foreach (var child in node.Branches)
        {
            if (Is(child, RuneSyntaxKind.Import) || Is(child, RuneSyntaxKind.Extends)) yield return child;
            else if (Is(child, RuneSyntaxKind.Pass) || Is(child, RuneSyntaxKind.StageBlock))
                foreach (var dependency in Dependencies(child)) yield return dependency;
        }
    }

    private void ResolveDependency(string owner, AbstractSyntaxTree node)
    {
        var reference = StringAt(node, 1);
        if (reference == null) return;
        string path;
        try { path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(owner)!, reference.Replace('\\', Path.DirectorySeparatorChar))); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        { Error("RUNE3001", ex.Message, owner, node); return; }
        if (_active.Contains(path))
        { Error("RUNE3002", $"Cyclic dependency: {path}", owner, node); return; }
        RuneSemanticDocument? target;
        try { target = _documents.TryGetValue(path, out var cached) ? cached : Visit(path, _load(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or KeyNotFoundException)
        { Error("RUNE3003", $"Cannot load '{reference}': {ex.Message}", owner, node); return; }
        if (target == null) return;
        if (Is(node, RuneSyntaxKind.Import) != target.IsModule)
            Error("RUNE3004", "Import requires a module; Extends requires a shader.", owner, node);
    }

    private IReadOnlyList<RuneSymbol> CollectSymbols(string path, AbstractSyntaxTree declaration)
    {
        var symbols = new List<RuneSymbol>();
        var keys = new HashSet<(string Kind, string Name)>();
        foreach (var node in declaration.Branches)
        {
            switch ((RuneSyntaxKind)node.Token.Type)
            {
                case RuneSyntaxKind.Properties:
                case RuneSyntaxKind.InstanceProperties:
                    foreach (var property in node.Branches.Where(n => Is(n, RuneSyntaxKind.Property)))
                        Add(Is(node, RuneSyntaxKind.Properties) ? "Property" : "InstanceProperty",
                            property.Branches.ElementAtOrDefault(1)?.Token.Content, property);
                    break;
                case RuneSyntaxKind.RenderTarget: Add("RenderTarget", StringAt(node, 1), node); break;
                case RuneSyntaxKind.Pass: Add("Pass", StringAt(node, 1), node); break;
                case RuneSyntaxKind.Requires: Add("Contract", StringAt(node, 1), node); break;
                case RuneSyntaxKind.Dispatch: Add("Dispatch", StringAt(node, 1), node); break;
                
                case RuneSyntaxKind.Document:
                case RuneSyntaxKind.Shader:
                case RuneSyntaxKind.Module:
                case RuneSyntaxKind.Abstract:
                case RuneSyntaxKind.Extends:
                case RuneSyntaxKind.Import:
                case RuneSyntaxKind.Implements:
                case RuneSyntaxKind.Bindings:
                case RuneSyntaxKind.Property:
                case RuneSyntaxKind.Attribute:
                case RuneSyntaxKind.Binding:
                case RuneSyntaxKind.Stage:
                case RuneSyntaxKind.Directive:
                case RuneSyntaxKind.InheritanceOperation:
                case RuneSyntaxKind.Value:
                case RuneSyntaxKind.Group:
                case RuneSyntaxKind.Token:
                case RuneSyntaxKind.Error:
                default:
                    break;
            }
        }
        return symbols.AsReadOnly();

        void Add(string kind, string? name, AbstractSyntaxTree node)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (!keys.Add((kind, name)))
                Error("RUNE3005", $"Duplicate {kind} '{name}'.", path, node);
            else symbols.Add(new RuneSymbol(kind, name, path, node));
        }
    }
}
