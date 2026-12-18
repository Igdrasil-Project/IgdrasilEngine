using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.LanguageServices;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

public sealed partial class RuneLanguageServer
{
    private readonly HashSet<string> _projectRoots = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private void InitializeProject(JsonElement parameters)
    {
        _projectRoots.Clear();
        void Add(JsonElement uri)
        {
            if (uri.ValueKind == JsonValueKind.String && RuneDocumentPath.FromFileUri(uri.GetString()) is { } path)
                _projectRoots.Add(Path.GetFullPath(path));
        }
        if (parameters.TryGetProperty("workspaceFolders", out var folders) && folders.ValueKind == JsonValueKind.Array)
            foreach (var folder in folders.EnumerateArray()) Add(folder.GetProperty("uri"));
        else if (parameters.TryGetProperty("rootUri", out var root)) Add(root);
    }

    private static bool IsRuneFile(string path) => Path.GetExtension(path).ToLowerInvariant() is ".rune" or ".runebase" or ".runemodule";

    private IEnumerable<string> ProjectFiles()
    {
        var paths = new HashSet<string>(_projectRoots.Comparer);
        foreach (var root in _projectRoots)
        {
            var pending = new Stack<string>(); pending.Push(root);
            while (pending.TryPop(out var directory))
            {
                string[] files, children;
                try { files = Directory.GetFiles(directory); children = Directory.GetDirectories(directory); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                foreach (var file in files) if (IsRuneFile(file)) paths.Add(file);
                foreach (var child in children)
                {
                    if (Path.GetFileName(child) is ".git" or ".idea" or "bin" or "obj" or "node_modules") continue;
                    try { if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) pending.Push(child); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
        foreach (var document in _documents.Values)
            if (CorePath(document.Source) is { } path && IsRuneFile(path)) paths.Add(path);
        return paths.OrderBy(p => p, StringComparer.Ordinal).ToArray();
    }

    private object ProjectSymbols(JsonElement parameters)
    {
        var query = parameters.GetProperty("query").GetString() ?? "";
        lock (_coreGate)
        {
            var index = RuneWorkspaceIndex.Build(_coreWorkspace, ProjectFiles());
            return index.Search(query).Select(symbol =>
            {
                var location = symbol.Declaration;
                var source = CoreRead(location.Document);
                var kind = symbol.Id.Kind switch { "Shader" or "Module" => 3, "Pass" => 12, "Contract" => 11, "Property" or "InstanceProperty" => 7, _ => 13 };
                return new { name = symbol.Name, kind, location = new { uri = source.Document, range = new RuneRange(source.Position(location.Offset), source.Position(location.Offset + location.Length)) } };
            }).ToArray();
        }
    }

    private string[] CoreAffectedUris(RuneSourceText source)
    {
        if (CorePath(source) is not { } path) return [];
        lock (_coreGate)
        {
            var affected = _coreWorkspace.Affected(path).ToHashSet(_projectRoots.Comparer);
            return _documents.Values.Where(d => d.Source.Document != source.Document && CorePath(d.Source) is { } p && affected.Contains(p)).Select(d => d.Source.Document).ToArray();
        }
    }

    private async Task RefreshCoreDependents(IEnumerable<string> uris)
    {
        foreach (var uri in uris)
            if (_documents.TryGetValue(uri, out var document))
                await Replace(document.Source, document.Version, true, false);
    }
}
