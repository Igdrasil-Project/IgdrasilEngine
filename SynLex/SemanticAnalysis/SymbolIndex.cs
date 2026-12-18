using System;
using System.Collections.Generic;
using System.Linq;
using SynLex.LanguageServices;

namespace SynLex.SemanticAnalysis;

public sealed record SymbolId(string Document, int Offset, string Kind);
public sealed record Symbol(SymbolId Id, string Name, SymbolLocation Declaration);
public sealed record SymbolReference(SymbolId Target, SymbolLocation Location);

/// <summary>Lexical scope with separate symbol namespaces and explicit ambiguity.</summary>
public sealed class SymbolScope
{
    private readonly Dictionary<(string Kind, string Name), List<Symbol>> _symbols = new();
    public SymbolScope? Parent { get; }
    public SymbolScope(SymbolScope? parent = null) => Parent = parent;
    public void Declare(Symbol symbol)
    {
        var key = (symbol.Id.Kind, symbol.Name);
        if (!_symbols.TryGetValue(key, out var list)) _symbols[key] = list = [];
        if (list.All(s => s.Id != symbol.Id)) list.Add(symbol);
    }
    public IReadOnlyList<Symbol> Lookup(string kind, string name) =>
        _symbols.TryGetValue((kind, name), out var list) ? list.ToArray() :
        Parent?.Lookup(kind, name) ?? Array.Empty<Symbol>();
}

/// <summary>Snapshot index; unresolved references must not be inserted by language adapters.</summary>
public sealed class SymbolIndex
{
    private readonly Dictionary<SymbolId, Symbol> _symbols = new();
    private readonly List<SymbolReference> _references = new();
    private readonly StringComparer _paths;
    public SymbolIndex(StringComparer? paths = null) => _paths = paths ?? StringComparer.Ordinal;
    public void Declare(Symbol symbol) => _symbols.Add(symbol.Id, symbol);
    public void Reference(SymbolReference reference)
    {
        if (!_symbols.ContainsKey(reference.Target)) throw new ArgumentException("Unknown symbol target.");
        if (!_references.Contains(reference)) _references.Add(reference);
    }
    public IReadOnlyList<Symbol> Symbols => _symbols.Values.ToArray();
    public IReadOnlyList<SymbolReference> References(SymbolId id) => _references.Where(r => r.Target == id).ToArray();
    public Symbol? Find(string document, int offset)
    {
        bool Contains(SymbolLocation l) => _paths.Equals(l.Document, document) && offset >= l.Offset && offset - l.Offset < l.Length;
        var ids = _symbols.Values.Where(s => Contains(s.Declaration)).Select(s => s.Id)
            .Concat(_references.Where(r => Contains(r.Location)).Select(r => r.Target)).Distinct().ToArray();
        return ids.Length == 1 ? _symbols[ids[0]] : null;
    }
}
