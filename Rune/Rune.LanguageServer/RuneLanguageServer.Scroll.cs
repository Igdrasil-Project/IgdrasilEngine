using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Semantics;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

public sealed partial class RuneLanguageServer
{
    private readonly ScrollWorkspace _scrollWorkspace = new();
    private readonly object _scrollGate = new();
    private void InitializeScroll(JsonElement parameters)
    {
        var roots = new List<string>();
        if (parameters.TryGetProperty("workspaceFolders", out var folders) && folders.ValueKind == JsonValueKind.Array)
            foreach (var folder in folders.EnumerateArray())
                if (ScrollWorkspace.LocalPath(folder.GetProperty("uri").GetString()) is { } folderPath) roots.Add(folderPath);
        if (roots.Count == 0 && parameters.TryGetProperty("rootUri", out var root) && ScrollWorkspace.LocalPath(root.GetString()) is { } localRoot) roots.Add(localRoot);
        if (roots.Count == 0 && parameters.TryGetProperty("rootPath", out var rootPath) && rootPath.ValueKind == JsonValueKind.String && Directory.Exists(rootPath.GetString())) roots.Add(rootPath.GetString()!);
        lock (_scrollGate) _scrollWorkspace.SetRoots(roots);
    }
    private RuneSourceText[] ScrollSources() => _documents.Values.Select(document => document.Source).ToArray();

    private string? HoverRune(RuneEditorSnapshot syntax, RunePosition position)
    {
        var header = RuneSymbolProvider.GetSymbols(syntax).FirstOrDefault(symbol => symbol.Category == "Shader");
        if (header is not null && position.Line == header.Range.Start.Line && position.Line == header.SelectionRange.End.Line &&
            position.Character >= header.Range.Start.Character && position.Character <= header.SelectionRange.End.Character)
        {
            string? key;
            lock (_scrollGate) key = _scrollWorkspace.AssetKey(syntax.Source.Document);
            if (key is not null)
                return "Use this asset key in your Scroll file:\n\n    shader: " + JsonSerializer.Serialize(key);
        }
        return RuneEditorFeatures.Hover(syntax, position);
    }
    private object? ScrollRequest(string method, RuneSourceText source, JsonElement parameters)
    {
        var opened = ScrollSources();
        var position = parameters.TryGetProperty("position", out var value) ? Position(value) : new RunePosition(0, 0);
        return method switch
        {
            "textDocument/completion" => ScrollCompletions(source, position, opened),
            "textDocument/hover" => _scrollWorkspace.Hover(source, position, opened) is { } hover ? new {contents = new {kind = "markdown", value = hover}} : null,
            "textDocument/definition" => _scrollWorkspace.Definition(source, position, opened),
            "textDocument/semanticTokens/full" => new {data = Array.Empty<int>()},
            "textDocument/references" or "textDocument/formatting" => Array.Empty<object>(),
            // Rune/Slang rename must never be applied to Scroll reference strings.
            _ => null
        };
    }
    private object[] ScrollCompletions(RuneSourceText source, RunePosition position, RuneSourceText[] opened)
    {
        var line = source.Line(position.Line); var colon = line.IndexOf(':');
        var editingValue = colon >= 0 && position.Character > colon;
        var start = editingValue ? colon + 1 : line.Length - line.TrimStart().Length;
        while (start < line.Length && char.IsWhiteSpace(line[start])) start++;
        var end = line.Length;
        if (!editingValue && colon >= 0)
        { end = colon + 1; while (end < line.Length && char.IsWhiteSpace(line[end])) end++; }
        var range = new RuneRange(new(position.Line, start), new(position.Line, end));
        return _scrollWorkspace.Complete(source, position, opened).Select(item =>
        {
            var completion = Completion(item);
            var newText = item.InsertText ?? item.Label;
            if (item.InsertText is null && (item.Detail.StartsWith("Enum =", StringComparison.Ordinal) || item.Detail is "Texture asset" or "Registered linear default texture" || colon >= 0 && line[..colon].Trim() is "shader" or "parent"))
                newText = JsonSerializer.Serialize(newText);
            completion["insertText"] = newText;
            completion["textEdit"] = JsonSerializer.SerializeToNode(new { range, newText }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            return (object)completion;
        }).ToArray();
    }
    private async Task AnalyzeScroll(RuneOpenDocument document, CancellationToken token)
    {
        await Task.Delay(Math.Min(30, _options.DiagnosticDebounce), token);
        IReadOnlyList<RuneDiagnostic> diagnostics;
        lock (_scrollGate) diagnostics = _scrollWorkspace.Analyze(document.Source, ScrollSources());
        token.ThrowIfCancellationRequested();
        document.LatestDiagnostics = diagnostics;
        await Publish(document, diagnostics, token);
    }
    private async Task RevalidateScroll(string? changed = null)
    {
        // Keep versions and cancellation in the existing document store; all open Scroll dependents
        // are cheap headless validations. A future graph index may narrow this conservative invalidation.
        foreach (var document in _documents.Values.Where(d => d.Source.Document != changed && ScrollWorkspace.IsScroll(d.Source.Document)).ToArray())
            await ReplaceScrollAnalysis(document);
    }
    private Task ReplaceScrollAnalysis(RuneOpenDocument document) => Replace(document.Source, document.Version, true, false);
}

