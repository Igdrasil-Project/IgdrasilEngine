using System.Text.Json.Nodes;
using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.LanguageServices;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

public sealed partial class RuneLanguageServer
{
    private readonly object _coreGate = new();
    private readonly RuneWorkspace _coreWorkspace = new();
    private static string? CorePath(RuneSourceText source) => ScrollWorkspace.IsScroll(source.Document)
        ? null : RuneDocumentPath.FromFileUri(source.Document);

    private void CoreUpdate(RuneSourceText source)
    {
        if (CorePath(source) is { } path)
            lock (_coreGate) _coreWorkspace.Update(path, source.Text);
    }

    private void CoreClose(string uri)
    {
        if (!ScrollWorkspace.IsScroll(uri) && RuneDocumentPath.FromFileUri(uri) is { } path)
            lock (_coreGate) _coreWorkspace.Close(path);
    }

    private void CoreDiskChanged(IEnumerable<string> paths)
    {
        lock (_coreGate)
            foreach (var path in paths) _coreWorkspace.NotifyDiskChanged(path);
    }

    private RuneWorkspaceAnalysis? CoreAnalysis(RuneSourceText source)
    {
        if (CorePath(source) is not { } path) return null;
        lock (_coreGate)
        {
            // Never replace a newer overlay with an older request snapshot.
            if (!_documents.TryGetValue(source.Document, out var current) ||
                !ReferenceEquals(current.Source, source)) return null;
            return _coreWorkspace.Analyze(path);
        }
    }

    private RuneEditorSnapshot CoreSnapshot(RuneSourceText source)
    {
        lock (_coreGate)
        {
            var analysis = CoreAnalysis(source);
            if (analysis is null)
            {
                if (CorePath(source) is not null)
                    throw new OperationCanceledException("Document snapshot is no longer current.");
                return RuneEditorSnapshot.Create(source, path => CoreRead(path).Text);
            }
            return RuneEditorSnapshot.FromAnalysis(source, _coreWorkspace.Syntax(analysis.Document.Path),
                analysis, path => CoreRead(path).Text);
        }
    }

    private RuneSourceText CoreRead(string path)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        foreach (var document in _documents.Values)
            if (comparer.Equals(CorePath(document.Source), path)) return document.Source;
        return new RuneSourceText(new Uri(path).AbsoluteUri, File.ReadAllText(path));
    }

    private object? CoreNavigate(string method, RuneSourceText source, RunePosition position, bool includeDeclaration)
    {
        if (method is not ("textDocument/definition" or "textDocument/references")) return null;
        lock (_coreGate)
        {
            var analysis = CoreAnalysis(source);
            if (analysis is null) return null;
            var offset = source.Offset(position);
            var index = method == "textDocument/references"
                ? RuneWorkspaceIndex.Build(_coreWorkspace, ProjectFiles().Append(analysis.Document.Path)).Index
                : analysis.Symbols;
            var symbol = index.Find(analysis.Document.Path, offset);
            if (symbol is null) return null;
            var locations = method == "textDocument/definition"
                ? new[] { symbol.Declaration }
                : RuneNavigation.References(index, analysis.Document.Path, offset)
                    .Concat(includeDeclaration ? new[] { symbol.Declaration } : []).Distinct().ToArray();
            return locations.Select(location =>
            {
                var target = CoreRead(location.Document);
                return new { uri = target.Document, range = new RuneRange(target.Position(location.Offset), target.Position(location.Offset + location.Length)) };
            }).ToArray();
        }
    }

    private RuneDiagnostic[]? CoreDiagnostics(RuneSourceText source)
    {
        lock (_coreGate)
        {
            var analysis = CoreAnalysis(source);
            if (analysis is null) return null;
            return analysis.Linked.Diagnostics.Distinct().Select(d =>
            {
                var target = CoreRead(d.Path);
                return new RuneDiagnostic(d.Code, RuneDiagnosticSeverity.Error, d.Message, target.Document,
                    new RuneRange(target.Position(d.Offset), target.Position(d.Offset + d.Length)));
            }).ToArray();
        }
    }

    private object CoreActions(RuneSourceText source, JsonElement parameters)
    {
        lock (_coreGate)
        {
            var analysis = CoreAnalysis(source);
            if (analysis is null) return Array.Empty<object>();
            var range = parameters.GetProperty("range");
            var start = source.Offset(Position(range.GetProperty("start")));
            var end = source.Offset(Position(range.GetProperty("end")));
            var parsed = _coreWorkspace.Syntax(analysis.Document.Path);
            return RuneEditing.MissingPunctuation(source, parsed)
                .Where(edit => edit.Offset >= start && edit.Offset <= end)
                .Select(edit => new
                {
                    title = "Insert " + edit.Text,
                    kind = "quickfix",
                    edit = new { documentChanges = new[] { new {
                        textDocument = new { uri = source.Document, version = _documents[source.Document].Version },
                        edits = new[] { new { range = new RuneRange(source.Position(edit.Offset), source.Position(edit.Offset)), newText = edit.Text } }
                    } } }
                }).ToArray();
        }
    }

    private string? CoreHover(RuneSourceText source, RunePosition position)
    {
        var offset = source.Offset(position);
        var analysis = CoreAnalysis(source);
        return (analysis is null ? null : RuneNavigation.Hover(analysis.Symbols, analysis.Document.Path, offset)?.Markdown)
            ?? RuneEditorServices.Hover(source, offset)?.Markdown;
    }

    private JsonObject[] CoreCompletion(RuneSourceText source, RunePosition position, JsonObject[] fallback)
    {
        var offset = source.Offset(position);
        var items = RuneEditorServices.Complete(source, offset).Concat(RuneNavigation.ExpectedLiterals(source, offset));
        var labels = fallback.Select(i => i["label"]?.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        return fallback.Concat(items.Where(i => labels.Add(i.Label)).Select(i => new JsonObject
        {
            ["label"] = i.Label, ["insertText"] = i.InsertText,
            ["documentation"] = new JsonObject { ["kind"] = "markdown", ["value"] = i.Documentation ?? "" }
        })).ToArray();
    }
}
