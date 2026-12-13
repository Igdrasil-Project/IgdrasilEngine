using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Scroll;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Semantics;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>Headless workspace adapter over canonical asset paths and unsaved editor snapshots.</summary>
public sealed class ScrollWorkspace
{
    private readonly Dictionary<string, (Dictionary<string, string> Paths, HashSet<string> Duplicates)> _indexes = new(PathComparer);
    private readonly List<string> _roots = [];
    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".hdr", ".tga", ".nic"];
    /// <summary>Sets workspace roots. Conventional Assets directories supply canonical project-relative keys.</summary>
    public void SetRoots(IEnumerable<string> roots)
    {
        _roots.Clear();
        foreach (var root in roots.Where(Directory.Exists)) _roots.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
        Refresh();
    }
    private static string? ProjectAssetRoot(string root)
    {
        foreach (var name in new[] {"igdrasil.build.json", "igdrasil.build.yaml", "igdrasil.build.yml"})
        {
            var manifest = Path.Combine(root, name); if (!File.Exists(manifest)) continue;
            try
            {
                string? directory = null;
                if (name.EndsWith(".json", StringComparison.Ordinal))
                {
                    using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
                    if (json.RootElement.TryGetProperty("assetDirectory", out var value)) directory = value.GetString();
                }
                else
                {
                    var yaml = new YamlDotNet.RepresentationModel.YamlStream(); yaml.Load(new StringReader(File.ReadAllText(manifest)));
                    if (yaml.Documents.FirstOrDefault()?.RootNode is YamlDotNet.RepresentationModel.YamlMappingNode mapping && mapping.Children.TryGetValue(new YamlDotNet.RepresentationModel.YamlScalarNode("assetDirectory"), out var value) && value is YamlDotNet.RepresentationModel.YamlScalarNode scalar) directory = scalar.Value;
                }
                if (!string.IsNullOrWhiteSpace(directory)) return Path.GetFullPath(directory, root);
            }
            catch (Exception error) when (error is IOException or System.Text.Json.JsonException or YamlDotNet.Core.YamlException or ArgumentException) { }
        }
        var assets = Path.Combine(root, "Assets");
        return Directory.Exists(assets) ? assets : null;
    }
    /// <summary>Refreshes file discovery after watched files are added or removed; excludes generated/build directories.</summary>
    public void Refresh() => _indexes.Clear();

    private (Dictionary<string, string> Paths, HashSet<string> Duplicates) Index(string root)
    {
        if (_indexes.TryGetValue(root, out var cached)) return cached;
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var directory))
        {
            try
            {
                foreach (var child in Directory.EnumerateDirectories(directory))
                    if (Path.GetFileName(child) is not ("bin" or "obj" or "artifacts" or "node_modules" or "build") && !Path.GetFileName(child).StartsWith('.') && (File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) pending.Push(child);
                foreach (var path in Directory.EnumerateFiles(directory))
                {
                    if (!Supported(path)) continue;
                    var key = KeyUnderRoot(path, root);
                    if (!paths.TryAdd(key, path)) duplicates.Add(key);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        return _indexes[root] = (paths, duplicates);
    }

    /// <summary>True for the official Scroll document extension.</summary>
    public static bool IsScroll(string uri) => uri.Split('?', '#')[0].EndsWith(".scroll", StringComparison.OrdinalIgnoreCase);
    private static bool Supported(string path) => Path.GetExtension(path).ToLowerInvariant() is ".rune" or ".shader" or ".scroll" || ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    private string Key(string path) => KeyUnderRoot(path, FindRoot(path));

    private static string KeyUnderRoot(string path, string? root) =>
        Path.ChangeExtension(root is null ? Path.GetFileName(path) : Path.GetRelativePath(root, path), null).Replace(Path.DirectorySeparatorChar, '/');

    private static bool IsUnder(string path, string directory)
    {
        var prefix = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && PathComparer.Equals(path[..prefix.Length], prefix);
    }

    private string? FindRoot(string path)
    {
        if (!Path.IsPathFullyQualified(path)) return null;
        var fullPath = Path.GetFullPath(path);
        var workspace = _roots.Where(root => IsUnder(fullPath, root)).MaxBy(root => root.Length);
        // A manifest may place a workspace's assets outside the workspace folder.
        if (workspace is null)
            foreach (var root in _roots)
                if (ProjectAssetRoot(root) is { } assets && IsUnder(fullPath, Path.GetFullPath(assets)))
                    return assets;

        for (var directory = Path.GetDirectoryName(fullPath); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            var assets = ProjectAssetRoot(directory);
            if (assets is not null && IsUnder(fullPath, assets))
                return assets;
            if (PathComparer.Equals(directory, workspace))
                return assets is null ? workspace : null;
        }
        return null;
    }

    internal string? AssetKey(string document)
    {
        if (LocalPath(document) is not { } path) return null;
        if (Path.GetExtension(path).ToLowerInvariant() is not (".rune" or ".shader" or ".scroll") || FindRoot(path) is not { } root) return null;
        var key = KeyUnderRoot(path, root);
        return Index(root).Duplicates.Contains(key) ? null : key;
    }

    internal static string? LocalPath(string? document)
    {
        if (!Uri.TryCreate(document, UriKind.Absolute, out var uri) || !uri.IsFile) return null;
        var path = uri.LocalPath;
        // VS Code percent-encodes the drive colon. .NET then leaves the URI's leading slash.
        if (OperatingSystem.IsWindows() && path.Length >= 4 && path[0] == '/' &&
            char.IsAsciiLetter(path[1]) && path[2] == ':' && path[3] == '/')
            path = path[1..];
        return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : null;
    }

    private static string PathOf(string uri) => LocalPath(uri) ?? uri;
    private static string UriOf(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    private Dictionary<string, RuneSourceText> Sources(RuneSourceText active, IReadOnlyList<RuneSourceText> opened)
    {
        var root = FindRoot(PathOf(active.Document));
        var sources = new Dictionary<string, RuneSourceText>(StringComparer.Ordinal);
        if (root is not null)
        {
            var (paths, duplicates) = Index(root);
            if (duplicates.Count != 0)
                throw new ScrollException([new("SCROLL2010", "Ambiguous project asset identities: " + string.Join(", ", duplicates), new(active.Document))]);
            foreach (var (key, path) in paths)
                if (File.Exists(path)) sources.Add(key, new(UriOf(path), ReadSource(path)));
        }
        foreach (var source in opened)
        {
            var path = PathOf(source.Document);
            if (!PathComparer.Equals(root, FindRoot(path))) continue;
            var key = KeyUnderRoot(path, root);
            if (sources.TryGetValue(key, out var existing) && !PathComparer.Equals(PathOf(existing.Document), path))
                throw new ScrollException([new("SCROLL2010", $"Ambiguous asset identity '{key}' for '{existing.Document}' and '{source.Document}'. Rename one asset stem.", new(active.Document))]);
            sources[key] = source;
        }
        return sources;
    }
    private static string ReadSource(string path) => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) ? "" : File.ReadAllText(path);

    private ScrollResolver Resolver(Dictionary<string, RuneSourceText> sources)
    {
        var definitions = new Dictionary<string, object?>(StringComparer.Ordinal);
        object? Lookup(string key)
        {
            if (definitions.TryGetValue(key, out var cached)) return cached;
            if (!sources.TryGetValue(key, out var source)) return null;
            return definitions[key] = IsScroll(source.Document) ? new ScrollAsset(source.Text, source.Document)
                : Path.GetExtension(PathOf(source.Document)).ToLowerInvariant() is ".rune" or ".shader" ? RuneSyntaxAnalyzer.Analyze(source).Definition : source;
        }
        return new(Lookup, (key, property) =>
        {
            var builtin = ScrollResolver.IsDefaultTextureReference(key);
            if (!builtin && (!sources.TryGetValue(key, out var texture) || !ImageExtensions.Contains(Path.GetExtension(PathOf(texture.Document)).ToLowerInvariant()))) throw new KeyNotFoundException($"Missing texture asset '{key}'.");
            if (property.Type == ShaderPropertyType.UIntTexture2D) throw new NotSupportedException("Workspace image assets are normalized textures; UIntTexture2D requires a registered runtime integer texture.");
            property.Metadata.ValidateTexture(!builtin && property.Metadata.Has("SRGB") ? ForgeRenderTargetColorFormat.Rgba8Srgb : ForgeRenderTargetColorFormat.Rgba8, 1);
        });
    }
    /// <summary>Validates an editor snapshot with its unsaved dependencies using the runtime Scroll resolver.</summary>
    public IReadOnlyList<RuneDiagnostic> Analyze(RuneSourceText source, IReadOnlyList<RuneSourceText> opened)
    {
        try
        {
            var sources = Sources(source, opened);
            _ = Resolver(sources).Resolve(Key(PathOf(source.Document)));
            return [];
        }
        catch (ScrollException error)
        {
            return error.Diagnostics.Select(d => new RuneDiagnostic(d.Code,
                FindRoot(PathOf(source.Document)) is null && d.Code is "SCROLL2001" or "SCROLL2005" or "SCROLL2009" ? RuneDiagnosticSeverity.Information : RuneDiagnosticSeverity.Error,
                d.Message, d.Location.Document, Range(d.Location, opened))).ToArray();
        }
    }
    private static RuneRange Range(ScrollLocation location, IReadOnlyList<RuneSourceText> sources)
    {
        var source = sources.FirstOrDefault(source => source.Document == location.Document);
        if (source is null && LocalPath(location.Document) is { } path && File.Exists(path)) source = new(location.Document, File.ReadAllText(path));
        var line = Math.Max(0, location.Line); var column = Math.Max(0, location.Column);
        var length = source is null ? location.Length : Math.Max(1, Math.Min(location.Length, source.Line(line).Length - column));
        return new(new(line, column), new(line, column + length));
    }
    private (ScrollDocument? Document, IShaderDefinitionSource? Shader, ResolvedScroll? Effective) Contract(RuneSourceText source, Dictionary<string, RuneSourceText> sources, int editingLine)
    {
        ScrollDocument? document = null;
        try { document = ScrollSerializer.Parse(source.Text, source.Document); }
        catch (ScrollException)
        {
            // Completion recovery only: omit the line being edited, then run the same YAML parser.
            var lines = source.Text.Split('\n');
            if (editingLine >= 0 && editingLine < lines.Length)
                lines[editingLine] = lines[editingLine].Length > 0 && char.IsWhiteSpace(lines[editingLine][0]) ? "  __ScrollCompletion: 0" : "";
            try { document = ScrollSerializer.Parse(string.Join('\n', lines), source.Document); } catch (ScrollException) { }
        }
        ResolvedScroll? effective = null;
        try { effective = Resolver(sources).Resolve(Key(PathOf(source.Document))); } catch (ScrollException) { }
        var key = document?.ShaderReference ?? effective?.ShaderReference;
        if (key is null && document?.ParentReference is { } parent)
            try { key = Resolver(sources).Resolve(parent).ShaderReference; } catch (ScrollException) { }
        var shader = key is not null && sources.TryGetValue(key, out var rune) ? RuneSyntaxAnalyzer.Analyze(rune).Definition : null;
        return (document, shader, effective);
    }
    /// <summary>Context-aware schema, property, enum, boolean and category-filtered asset completion.</summary>
    public IReadOnlyList<RuneCompletionItem> Complete(RuneSourceText source, RunePosition position, IReadOnlyList<RuneSourceText> opened)
    {
        var sources = Sources(source, opened);
        var line = source.Line(position.Line);
        var prefix = line[..Math.Min(position.Character, line.Length)];
        var colon = prefix.IndexOf(':');
        var key = colon < 0 ? prefix.Trim() : prefix[..colon].Trim();
        var nested = prefix.Length != 0 && char.IsWhiteSpace(prefix[0]);
        RuneCompletionItem Item(string label, string detail, string? insert = null) => new(label, detail, detail, 12, insert);
        IEnumerable<RuneCompletionItem> Assets(string extension) => sources.Where(pair => Path.GetExtension(PathOf(pair.Value.Document)).Equals(extension, StringComparison.OrdinalIgnoreCase)).Select(pair => Item(pair.Key, pair.Value.Document));
        if (!nested)
        {
            if (colon < 0) return new[] {"version", "name", "type", "shader", "parent", "parameters"}.Select(field => Item(field, RootDocumentation(field), field + ": ")).ToArray();
            if (key == "shader") return Assets(".rune").Concat(Assets(".shader")).ToArray();
            if (key == "parent") return Assets(".scroll").Where(item => item.Label != Key(PathOf(source.Document))).ToArray();
            if (key == "type") return [Item("Pipeline", "Configured Rune graphics/compute pass schedule")];
            if (key == "version") return [Item("1", "Scroll v1")];
            return [];
        }
        var (document, shader, effective) = Contract(source, sources, position.Line);
        if (shader is null) return [];
        if (colon < 0) return shader.Properties.Where(p => document?.ParameterOverrides.ContainsKey(p.Name) != true || p.Name == key).Select(p => Item(p.Name, Describe(p, effective?.EffectiveParameters.GetValueOrDefault(p.Name)), p.Name + ": ")).ToArray();
        var property = shader.Properties.FirstOrDefault(p => p.Name == key);
        if (property is null) return [];
        if (property.Type == ShaderPropertyType.Bool) return [Item("true", "Bool"), Item("false", "Bool")];
        if (property.Type is ShaderPropertyType.Texture2D or ShaderPropertyType.UIntTexture2D)
        {
            if (property.Type == ShaderPropertyType.UIntTexture2D) return [];
            return sources.Where(pair => ImageExtensions.Contains(Path.GetExtension(PathOf(pair.Value.Document)).ToLowerInvariant())).Select(pair => Item(pair.Key, "Texture asset")).Concat(new[] {"white", "black", "normal"}.Select(name => Item(name, "Registered linear default texture"))).ToArray();
        }
        return property.Metadata.EnumOptions.Select(option => Item(option.Label, "Enum = " + option.Value)).Concat(property.Metadata.EnumValues.Select(value => Item(value.ToString(System.Globalization.CultureInfo.InvariantCulture), "Enum numeric value"))).ToArray();
    }
    private static string RootDocumentation(string key) => key switch
    {
        "version" => "Required format version. Only 1 is supported.", "name" => "Display name; does not replace the canonical project asset identifier.",
        "type" => "Instance category. Scroll v1 supports Pipeline.", "shader" => "Canonical project key of a Rune program. Inherited children retain the same program.",
        "parent" => "Optional single parent Scroll asset. Cycles are rejected.", _ => "Local overrides typed and validated by Rune Properties. Unspecified values inherit."
    };
    private static string Describe(ShaderPropertyDefinition property, ScrollParameter? value) =>
        $"{property.Type} {property.Name}; Rune default: {property.DefaultValue}\n" + string.Join(" ", property.Attributes.Select(a => a.ToString())) +
        (value is null ? "" : $"\nEffective: {ShaderPropertyDefinition.FormatValue(value.Value)}; source: {value.SourceAsset ?? "Rune default"} ({value.Location.Document})");
    /// <summary>Hover including Rune constraints and effective-value provenance.</summary>
    public string? Hover(RuneSourceText source, RunePosition position, IReadOnlyList<RuneSourceText> opened)
    {
        var line = source.Line(position.Line); var colon = line.IndexOf(':'); if (colon < 0) return null;
        var key = line[..colon].Trim();
        if (!char.IsWhiteSpace(line[0]))
        {
            var documentation = RootDocumentation(key);
            if (key == "name" && AssetKey(source.Document) is { } assetKey)
                return documentation + "\n\nUse this asset key to inherit from this Scroll:\n\n    parent: " + System.Text.Json.JsonSerializer.Serialize(assetKey);
            return documentation;
        }
        var (_, shader, effective) = Contract(source, Sources(source, opened), position.Line);
        return shader?.Properties.FirstOrDefault(p => p.Name == key) is { } property ? Describe(property, effective?.EffectiveParameters.GetValueOrDefault(key)) : null;
    }
    /// <summary>Returns asset and Rune property declaration locations; generated declarations are never editable.</summary>
    public object[] Definition(RuneSourceText source, RunePosition position, IReadOnlyList<RuneSourceText> opened)
    {
        var sources = Sources(source, opened); var line = source.Line(position.Line); var colon = line.IndexOf(':'); if (colon < 0) return [];
        var key = line[..colon].Trim(); var reference = line[(colon + 1)..].Trim().Trim('"', '\'');
        var contract = Contract(source, sources, position.Line);
        if (char.IsWhiteSpace(line[0]) && position.Character <= colon && contract.Shader is not null)
        {
            var shaderKey = contract.Document?.ShaderReference ?? contract.Effective?.ShaderReference;
            if (shaderKey is null && contract.Document?.ParentReference is { } parent)
                try { shaderKey = Resolver(sources).Resolve(parent).ShaderReference; } catch (ScrollException) { }
            if (shaderKey is not null && sources.TryGetValue(shaderKey, out var shaderSource))
                for (var index = 0; index < shaderSource.LineCount; index++)
                {
                    var match = Regex.Match(shaderSource.Line(index), @"\b" + Regex.Escape(key) + @"\s*=");
                    if (match.Success) return [new { uri = shaderSource.Document, range = new RuneRange(new(index, match.Index), new(index, match.Index + key.Length)) }];
                }
        }
        if (sources.TryGetValue(reference, out var asset)) return [new {uri = asset.Document, range = asset.LineRange(0)}];
        return [];
    }
    /// <summary>Structured document fields and local parameter symbols.</summary>
    public static object[] Symbols(RuneSourceText source)
    {
        try
        {
            var document = ScrollSerializer.Parse(source.Text, source.Document);
            return document.SourceLocations.Select(pair => (object)new {name = pair.Key, kind = 7, range = Range(pair.Value, [source]), selectionRange = Range(pair.Value, [source])})
                .Concat(document.ParameterOverrides.Select(pair => (object)new {name = pair.Key, kind = 7, range = Range(pair.Value.NameLocation, [source]), selectionRange = Range(pair.Value.NameLocation, [source])})).ToArray();
        }
        catch (ScrollException) { return []; }
    }
}
