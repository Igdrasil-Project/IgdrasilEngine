using IgdrasilEngine.RuneTooling.Core.Syntax;
using SynLex.SemanticAnalysis;
using SynLex.Workspace;

namespace IgdrasilEngine.RuneTooling.Core.LanguageServices;

public sealed record RuneWorkspaceAnalysis(DocumentSnapshot Document, RuneSemanticResult Semantic,
    RuneLinkedProgram Linked, SymbolIndex Symbols);

/// <summary>Single-threaded analysis session. Disk changes must be reported by the host.</summary>
public sealed class RuneWorkspace
{
    private readonly SourceWorkspace _sources;
    private readonly DependencyGraph _graph;
    private readonly Func<string, string> _read;
    private readonly Dictionary<string, (long Version, RuneParseResult Result)> _syntax;
    private readonly Dictionary<string, RuneWorkspaceAnalysis> _analysis;
    private readonly HashSet<string> _overlays;
    public RuneWorkspace(Func<string, string>? read = null)
    {
        _sources = new(); _graph = new(_sources.Paths); _read = read ?? File.ReadAllText;
        _syntax = new(_sources.Paths); _analysis = new(_sources.Paths); _overlays = new(_sources.Paths);
    }
    public DocumentSnapshot Update(string path, string text)
    {
        path = _sources.Normalize(path); _overlays.Add(path);
        var old = _sources.Get(path); var next = _sources.Set(path, text);
        if (old?.Version != next.Version) Invalidate(path);
        return next;
    }
    public void Close(string path)
    {
        path = _sources.Normalize(path); _overlays.Remove(path); NotifyDiskChanged(path);
    }
    public void NotifyDiskChanged(string path)
    {
        path = _sources.Normalize(path);
        if (_overlays.Contains(path)) return;
        _sources.Remove(path); Invalidate(path);
    }
    private void Invalidate(string path)
    {
        _syntax.Remove(path);
        var affected = _graph.Affected(path);
        foreach (var owner in affected) { _analysis.Remove(owner); _graph.Remove(owner); }
    }
    private DocumentSnapshot Load(string path) => _sources.Get(path) ?? _sources.Set(path, _read(path));
    private static RuneSourceText Source(DocumentSnapshot snapshot) => new(snapshot.Path, snapshot.Text);
    private RuneParseResult Parse(RuneSourceText source)
    {
        var snapshot = _sources.Get(source.Document) ?? throw new InvalidOperationException("Unknown snapshot.");
        if (_syntax.TryGetValue(snapshot.Path, out var cached) && cached.Version == snapshot.Version) return cached.Result;
        var result = RuneParser.Parse(source); _syntax[snapshot.Path] = (snapshot.Version, result); return result;
    }
    public RuneWorkspaceAnalysis Analyze(string path)
    {
        path = _sources.Normalize(path);
        if (_analysis.TryGetValue(path, out var cached)) return cached;
        var root = Load(path); var observed = new HashSet<string>(_sources.Paths);
        RuneSourceText Dependency(string dependency)
        {
            dependency = _sources.Normalize(dependency); observed.Add(dependency);
            return Source(Load(dependency));
        }
        var semantic = RuneSemanticAnalyzer.Analyze(path, Source(root), Dependency, _sources.Paths, Parse);
        var linked = RuneLinker.Link(semantic, _sources.Paths);
        var result = new RuneWorkspaceAnalysis(root, semantic, linked, RuneReferenceIndex.Build(semantic));
        _graph.Replace(path, observed); _analysis[path] = result; return result;
    }
    public RuneParseResult Syntax(string path) => Parse(Source(Load(_sources.Normalize(path))));
    public IReadOnlyCollection<string> Affected(string path) => _graph.Affected(_sources.Normalize(path));
}
