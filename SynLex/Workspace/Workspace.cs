using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SynLex.Workspace;

public sealed record DocumentSnapshot(string Path, string Text, long Version);

/// <summary>Single-owner workspace. Versions are monotonically increasing, including after removal.</summary>
public sealed class SourceWorkspace
{
    private readonly Dictionary<string, DocumentSnapshot> _documents;
    private long _version;
    public StringComparer Paths { get; }
    public SourceWorkspace(StringComparer? paths = null)
    {
        Paths = paths ?? (OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        _documents = new(Paths);
    }
    public string Normalize(string path) => Path.GetFullPath(path);
    public DocumentSnapshot? Get(string path) => _documents.TryGetValue(Normalize(path), out var value) ? value : null;
    public IReadOnlyList<DocumentSnapshot> Documents => _documents.Values.ToArray();
    public DocumentSnapshot Set(string path, string text)
    {
        path = Normalize(path);
        if (_documents.TryGetValue(path, out var old) && old.Text == text) return old;
        return _documents[path] = new(path, text, checked(++_version));
    }
    public bool Remove(string path) => _documents.Remove(Normalize(path));
}

/// <summary>Records observed dependencies, including missing files. Replace edges after each analysis.</summary>
public sealed class DependencyGraph
{
    private readonly Dictionary<string, HashSet<string>> _forward, _reverse;
    private readonly StringComparer _paths;
    public DependencyGraph(StringComparer paths)
    { _paths = paths; _forward = new(paths); _reverse = new(paths); }
    public void Remove(string owner)
    {
        if (!_forward.Remove(owner, out var previous)) return;
        foreach (var dependency in previous)
            if (_reverse.TryGetValue(dependency, out var owners))
            { owners.Remove(owner); if (owners.Count == 0) _reverse.Remove(dependency); }
    }
    public void Replace(string owner, IEnumerable<string> dependencies)
    {
        var next = new HashSet<string>(dependencies, _paths);
        Remove(owner);
        _forward[owner] = next;
        foreach (var dependency in next)
        {
            if (!_reverse.TryGetValue(dependency, out var owners)) _reverse[dependency] = owners = new(_paths);
            owners.Add(owner);
        }
    }
    public IReadOnlyCollection<string> Affected(string path)
    {
        var seen = new HashSet<string>(_paths); var queue = new Queue<string>(); queue.Enqueue(path);
        while (queue.Count != 0)
        {
            var current = queue.Dequeue(); if (!seen.Add(current)) continue;
            if (_reverse.TryGetValue(current, out var owners)) foreach (var owner in owners) queue.Enqueue(owner);
        }
        return seen.ToArray();
    }
}
