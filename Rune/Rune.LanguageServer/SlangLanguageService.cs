using IgdrasilEngine.RuneTooling.Core.LanguageServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Lexer;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>Embedded Slang operations resolved by the real compiler language service, with bounded process lifetime.</summary>
internal sealed partial class SlangLanguageService : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "igdrasil-rune-slangd-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, SlangProjection> _projections = new();
    private readonly Dictionary<string, Dictionary<RuneRange, SlangSymbolIdentity?>> _identities = new();
    private SlangProcessClient? _client;
    private string? _configuration;

    internal async Task<IReadOnlyList<JsonObject>> Complete(RuneEditorSnapshot syntax, RunePosition position, RuneServerOptions options, CancellationToken token)
    {
        var body = BodyAt(syntax, position);
        if (body is null) return [];
        return await Run<IReadOnlyList<JsonObject>>(options, token, async deadline =>
        {
            var projection = await Open(syntax, body, options, deadline);
            var result = await _client!.Request("textDocument/completion", new { textDocument = new { uri = projection.Source.Document }, position = projection.ToVirtual(position) }, deadline);
            var items = result.ValueKind == JsonValueKind.Array ? result : result.ValueKind == JsonValueKind.Object && result.TryGetProperty("items", out var entries) ? entries : default;
            var mapped = new List<JsonObject>();
            if (items.ValueKind != JsonValueKind.Array) return mapped;
            foreach (var item in items.EnumerateArray())
            {
                var native = JsonNode.Parse(item.GetRawText())!.AsObject();
                var completion = MapCompletion(native, projection);
                if (completion is null) continue;
                completion["data"] = new JsonObject { ["runeDocument"] = syntax.Source.Document, ["sourceHash"] = SourceHash(syntax.Source.Text), ["position"] = JsonSerializer.SerializeToNode(position, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }), ["slangItem"] = JsonNode.Parse(item.GetRawText()) };
                mapped.Add(completion);
            }
            return mapped;
        });
    }

    internal async Task<JsonObject?> ResolveCompletion(RuneEditorSnapshot syntax, JsonElement item, RuneServerOptions options, CancellationToken token)
    {
        if (!item.TryGetProperty("data", out var data) || !data.TryGetProperty("sourceHash", out var hash)) return JsonNode.Parse(item.GetRawText())!.AsObject();
        if(hash.GetString()!=SourceHash(syntax.Source.Text)) throw new InvalidOperationException("Completion belongs to an older Rune document version; request completion again.");
        var position = ReadPosition(data.GetProperty("position"));
        var body = BodyAt(syntax, position);
        if (body is null) return JsonNode.Parse(item.GetRawText())!.AsObject();
        return await Run<JsonObject?>(options, token, async deadline =>
        {
            var projection = await Open(syntax, body, options, deadline);
            var resolved = await _client!.Request("completionItem/resolve", data.GetProperty("slangItem"), deadline);
            var mapped = resolved.ValueKind == JsonValueKind.Object ? MapCompletion(JsonNode.Parse(resolved.GetRawText())!.AsObject(), projection) : null;
            if (mapped is null) return JsonNode.Parse(item.GetRawText())!.AsObject();
            mapped["data"] = JsonNode.Parse(data.GetRawText());
            return mapped;
        });
    }

    internal async Task<JsonNode?> Describe(RuneEditorSnapshot syntax, string method, RunePosition position, RuneServerOptions options, CancellationToken token)
    {
        var body = BodyAt(syntax, position);
        if (body is null) return null;
        return await Run<JsonNode?>(options, token, async deadline =>
        {
            var projection = await Open(syntax, body, options, deadline);
            var result = await _client!.Request(method, new { textDocument = new { uri = projection.Source.Document }, position = projection.ToVirtual(position) }, deadline);
            if (result.ValueKind != JsonValueKind.Object) return null;
            var node = JsonNode.Parse(result.GetRawText())!.AsObject();
            if (node["range"] is { } range)
            {
                var mapped = projection.ToOriginal(ReadRange(JsonSerializer.SerializeToElement(range)));
                if (mapped is null) node.Remove("range"); else node["range"] = JsonSerializer.SerializeToNode(mapped, CamelCase);
            }
            CleanDocumentation(node, projection);
            return node;
        });
    }

    private static readonly JsonSerializerOptions CamelCase = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static string SourceHash(string source) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
    private static JsonObject? MapCompletion(JsonObject native, SlangProjection projection)
    {
        var result = native.DeepClone().AsObject();
        if (result["textEdit"] is JsonObject edit)
            foreach (var name in new[] { "range", "insert", "replace" })
                if (edit[name] is { } value)
                {
                    var range = projection.ToOriginal(ReadRange(JsonSerializer.SerializeToElement(value)));
                    if (range is null) return null;
                    edit[name] = JsonSerializer.SerializeToNode(range, CamelCase);
                }
        if (result["additionalTextEdits"] is JsonArray additional)
            foreach (var item in additional.OfType<JsonObject>())
            {
                var range = projection.ToOriginal(ReadRange(JsonSerializer.SerializeToElement(item["range"])));
                if (range is null) return null; // No auto-import edits into generated preamble.
                item["range"] = JsonSerializer.SerializeToNode(range, CamelCase);
            }
        result.Remove("command");
        CleanDocumentation(result, projection);
        return result;
    }
    private static void CleanDocumentation(JsonNode node, SlangProjection projection)
    {
        if (node is JsonObject obj)
        {
            foreach (var key in obj.Select(pair => pair.Key).ToArray())
                if (obj[key] is JsonValue value && value.TryGetValue<string>(out var text) && key is "value" or "documentation" or "detail")
                    obj[key] = Regex.Replace(text.Replace(new Uri(projection.Source.Document).LocalPath, projection.Syntax.Source.Document, StringComparison.OrdinalIgnoreCase), @"(?m)^Defined in[^\r\n]*", "Defined in the Rune shader stage.");
                else if (obj[key] is { } child) CleanDocumentation(child, projection);
        }
        else if (node is JsonArray array) foreach (var child in array.Where(item => item is not null)) CleanDocumentation(child!, projection);
    }

    internal async Task<object?> Navigate(RuneEditorSnapshot syntax, string method, RunePosition position, string? newName, bool includeDeclaration, RuneServerOptions options, CancellationToken token)
    {
        var body = BodyAt(syntax, position);
        if (body is null) return null;
        return await Run<object?>(options, token, async deadline =>
        {
            var projection = await Open(syntax, body, options, deadline);
            var identifier = projection.At(position);
            if (identifier is null) return null;
            var identities = await Identities(projection, identifier.Text, deadline);
            var range = TokenRange(projection, identifier);
            var identity = identities.GetValueOrDefault(range);
            if (identity is null)
            {
                var self = new SlangSymbolIdentity(SlangSymbolIdentity.Normalize(projection.Source.Document), range);
                if (identities.Values.Contains(self) || await IsDeclaration(projection, identifier, deadline)) identity = self;
            }
            if (identity is null) return null;
            var local = identity.Uri == SlangSymbolIdentity.Normalize(projection.Source.Document);
            var declaration = local ? projection.ToOriginal(identity.Range) : null;
            if (method == "textDocument/definition")
                return declaration is { } mapped ? new[] { new { uri = syntax.Source.Document, range = mapped } } :
                    local ? null : new[] { new { uri = IdentityUri(identity.Uri), range = identity.Range } };
            if (declaration is null) return null; // Generated preamble and external libraries are never writable Rune symbols.
            var occurrences = identities.Where(item => item.Value == identity).Select(item => item.Key).Append(identity.Range).Distinct().ToArray();
            var mappedOccurrences = occurrences.Select(projection.ToOriginal).Where(item => item.HasValue).Select(item => item!.Value).ToArray();
            if (method == "textDocument/references") return mappedOccurrences.Where(item => includeDeclaration || item != declaration.Value).Select(item => new { uri = syntax.Source.Document, range = item }).ToArray();
            var bodyTokens = RuneLexer.Scan(new(syntax.Source.Document, body.Text)).Tokens;
            if (bodyTokens.Any(item => item.Text == "#")) throw new ArgumentException("Rename across Slang preprocessing requires expansion-aware edits; no partial rename was produced.");
            if (HasPrototype(bodyTokens, identifier.Text)) throw new ArgumentException("Rename of a function with separate prototypes requires declaration linking; no partial rename was produced.");
            if (identifier.Text == "main") throw new ArgumentException("The configured shader entry point cannot be renamed from an embedded stage.");
            if (method == "textDocument/prepareRename") return new { range = projection.ToOriginal(range), placeholder = identifier.Text };
            ValidateName(newName!);
            if (newName != identifier.Text && RuneLexer.Scan(new(syntax.Source.Document, projection.Source.Text)).Tokens.Any(item => item.Kind == RuneTokenKind.Identifier && item.Text == newName))
                throw new ArgumentException("The new name already occurs in this Slang translation unit and may capture another declaration.");
            return mappedOccurrences.Select(item => new RuneTextEdit(item, newName!)).ToArray();
        });
    }

    internal async Task<IReadOnlyList<RuneTextEdit>> Format(RuneEditorSnapshot syntax, int tabSize, bool spaces, RuneServerOptions options, CancellationToken token)
    {
        if (syntax.Diagnostics.Any(item => item.Severity == RuneDiagnosticSeverity.Error)) return [];
        var envelope = RuneStructureServices.Format(syntax.Source, tabSize, spaces).FirstOrDefault()?.NewText ?? syntax.Source.Text;
        var formattedSyntax = RuneEditorSnapshot.Create(new(syntax.Source.Document, envelope));
        var bodies = formattedSyntax.Lexical.Tokens.Where(item => item.Kind == RuneTokenKind.EmbeddedSource).ToArray();
        if (bodies.Length == 0) return RuneStructureServices.Format(syntax.Source, tabSize, spaces);
        return await Run<IReadOnlyList<RuneTextEdit>>(options, token, async deadline =>
        {
            var replacements = new List<(RuneToken Body, string Text)>();
            foreach (var body in bodies)
            {
                EnsureFormatter(options.ClangFormatPath);
                _client!.Settings["slang.format.clangFormatStyle"] = $"{{BasedOnStyle: Microsoft, IndentWidth: {Math.Clamp(tabSize, 1, 16)}, UseTab: {(spaces ? "Never" : "Always")}, TabWidth: {Math.Clamp(tabSize, 1, 16)}, ColumnLimit: 100}}";
                await _client.Configure(deadline);
                var projection = await Open(formattedSyntax, body, options, deadline, true);
                var result = await _client!.Request("textDocument/formatting", new { textDocument = new { uri = projection.Source.Document }, options = new { tabSize, insertSpaces = spaces } }, deadline);
                if (result.ValueKind != JsonValueKind.Array) throw new InvalidOperationException("slangd returned no formatting edits. Check clangFormatPath.");
                var bodyText = body.Text;
                var edits = result.EnumerateArray().Select(item => (Range: ReadRange(item.GetProperty("range")), Text: item.GetProperty("newText").GetString()!))
                    .Where(item => projection.ToOriginal(item.Range) is not null).OrderByDescending(item => projection.Source.Offset(item.Range.Start));
                foreach (var edit in edits)
                {
                    var start = projection.Source.Offset(edit.Range.Start) - projection.PrefixLength;
                    var end = projection.Source.Offset(edit.Range.End) - projection.PrefixLength;
                    bodyText = bodyText[..start] + edit.Text + bodyText[end..];
                }
                // clang-format emits top-level Slang. Nest it under the Rune stage with the editor's indentation policy.
                var lines = bodyText.Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\r', '\n').Split('\n');
                var common = lines.Where(line => line.Trim().Length > 0).Select(line => line.Length - line.TrimStart(' ', '\t').Length).DefaultIfEmpty(0).Min();
                var header = formattedSyntax.Source.Line(formattedSyntax.Source.Position(body.Offset).Line);
                var indent = header[..(header.Length - header.TrimStart(' ', '\t').Length)] + (spaces ? new string(' ', Math.Clamp(tabSize, 1, 16)) : "\t");
                var newline = syntax.Source.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                var rebuilt = newline + string.Join(newline, lines.Select(line => line.Trim().Length == 0 ? "" : indent + line[Math.Min(common, line.Length)..])) + newline;
                replacements.Add((body, rebuilt));
            }
            foreach (var (body, text) in replacements.OrderByDescending(item => item.Body.Offset)) envelope = envelope[..body.Offset] + text + envelope[(body.Offset + body.Length)..];
            if (RuneEditorSnapshot.Create(new(syntax.Source.Document, envelope)).Diagnostics.Any(item => item.Severity == RuneDiagnosticSeverity.Error))
                throw new InvalidOperationException("Slang formatting would invalidate the Rune envelope; no edits were produced.");
            return (IReadOnlyList<RuneTextEdit>)(envelope == syntax.Source.Text ? [] : new RuneTextEdit[] { new(new(new(0, 0), syntax.Source.Position(syntax.Source.Text.Length)), envelope) });
        });
    }

    internal async Task<IReadOnlyList<RuneDiagnostic>> Analyze(RuneEditorSnapshot syntax, RuneServerOptions options, CancellationToken token)
    {
        return await Run(options, token, async deadline =>
        {
            var result = new List<RuneDiagnostic>();
            foreach (var body in syntax.Lexical.Tokens.Where(item => item.Kind == RuneTokenKind.EmbeddedSource))
            {
                var projection = await Open(syntax, body, options, deadline);
                // Semantic request acts as a barrier after didOpen/configuration, while diagnostics are pumped independently.
                var semanticToken = projection.Tokens.LastOrDefault();
                await _client!.Request("textDocument/hover", new { textDocument = new { uri = projection.Source.Document }, position = projection.Source.Position(semanticToken?.Offset ?? projection.PrefixLength) }, deadline);
                if(await _client.Diagnostics(projection.Source.Document,deadline) is { } nativeDiagnostics)
                    result.AddRange(MapDiagnostics(projection,nativeDiagnostics));
                if (!options.StaticAnalysis || RuneLexer.Scan(new(syntax.Source.Document, body.Text)).Tokens.Any(item => item.Text == "#")) continue;
                var lexical = RuneLexer.Scan(new(syntax.Source.Document, body.Text)).Tokens.Where(item => item.Kind is not (RuneTokenKind.Comment or RuneTokenKind.String)).ToArray();
                // Only simple typed declarations are lint candidates; uses are resolved by slangd, including shadowed names.
                var candidates = lexical.Select((item, index) => (item, index)).Where(pair => pair.index > 0 && pair.item.Kind == RuneTokenKind.Identifier &&
                    Regex.IsMatch(lexical[pair.index - 1].Text, @"^(?:var|let|auto|bool|u?int|half|float|double)(?:[1-4](?:x[1-4])?)?$") &&
                    pair.index + 1 < lexical.Length && lexical[pair.index + 1].Text is "=" or ";" or "," or ")").Take(128);
                foreach (var (candidate, _) in candidates)
                {
                    var identifier = projection.Tokens.First(item => item.Offset == projection.PrefixLength + candidate.Offset);
                    var identities = await Identities(projection, candidate.Text, deadline);
                    var declaration = new SlangSymbolIdentity(SlangSymbolIdentity.Normalize(projection.Source.Document), TokenRange(projection, identifier));
                    if (identities.Values.Any(identity => identity == declaration) || !await IsDeclaration(projection, identifier, deadline, true)) continue;
                    result.Add(new("SLANG3001", RuneDiagnosticSeverity.Information, $"Local variable or parameter '{candidate.Text}' is never referenced in this stage.", syntax.Source.Document, projection.ToOriginal(declaration.Range)!.Value));
                }
            }
            return (IReadOnlyList<RuneDiagnostic>)result;
        });
    }

    private async Task<T> Run<T>(RuneServerOptions options, CancellationToken token, Func<CancellationToken, Task<T>> action)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(options.CompilationTimeout);
        await _gate.WaitAsync(timeout.Token);
        try
        {
            var executable = options.SlangLanguageServerPath;
            if (string.IsNullOrWhiteSpace(executable))
            {
                var directory = Path.GetDirectoryName(options.SlangCompilerPath);
                executable = string.IsNullOrEmpty(directory) ? "slangd" : Path.Combine(directory, "slangd" + (OperatingSystem.IsWindows() ? ".exe" : ""));
            }
            var configuration = executable + "|" + options.ClangFormatPath;
            if (_client is null || !_client.IsAlive || _configuration != configuration)
            {
                await Reset();
                _client = new(executable, options.ClangFormatPath);
                _configuration = configuration;
                Directory.CreateDirectory(_directory);
                await _client.Initialize(_directory, timeout.Token);
            }
            return await action(timeout.Token);
        }
        catch (OperationCanceledException) { await Reset(); if (token.IsCancellationRequested) throw; throw new TimeoutException("Embedded Slang operation timed out; slangd was terminated and will restart on the next request."); }
        finally { _gate.Release(); }
    }

    internal async Task Close(string document)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await _gate.WaitAsync(timeout.Token);
        try
        {
            foreach (var (key, projection) in _projections.Where(item => item.Value.Syntax.Source.Document == document).ToArray())
            {
                var normalized = SlangSymbolIdentity.Normalize(projection.Source.Document);
                if (_client is not null && _client.IsAlive) await _client.Notify("textDocument/didClose", new { textDocument = new { uri = projection.Source.Document } }, timeout.Token);
                _client?.ForgetDiagnostics(projection.Source.Document);
                var path = new Uri(projection.Source.Document).LocalPath;
                if (Path.GetDirectoryName(Path.GetFullPath(path)) == Path.GetFullPath(_directory)) File.Delete(path);
                _projections.Remove(key);
            }
            _identities.Clear();
        }
        finally { _gate.Release(); }
    }

    private async Task<SlangProjection> Open(RuneEditorSnapshot syntax, RuneToken body, RuneServerOptions options, CancellationToken token, bool formatting = false)
    {
        Directory.CreateDirectory(_directory);
        var key = syntax.Source.Document + "#" + syntax.Lexical.Tokens.Where(item => item.Kind == RuneTokenKind.EmbeddedSource).ToList().IndexOf(body) + (formatting ? "#format" : "");
        var path = Path.Combine(_directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24] + ".slang");
        var projection = new SlangProjection(syntax, body, path, !formatting);
        if (_projections.TryGetValue(key, out var previous) && previous.Source.Text == projection.Source.Text)
        {
            // Native text/version is unchanged, but Rune envelope edits can change every original line mapping.
            projection.Version=previous.Version;
            _projections[key]=projection;
            return projection;
        }
        if (_projections.Count >= 64 && !_projections.ContainsKey(key)) throw new InvalidOperationException("Close some Rune documents before opening more embedded stages (limit: 64).");
        if (RuneDocumentPath.FromFileUri(syntax.Source.Document) is { } original)
        {
            var directories = _projections.Values.Select(item => Path.GetDirectoryName(RuneDocumentPath.FromFileUri(item.Syntax.Source.Document)))
                .Append(Path.GetDirectoryName(original)).Where(item => item is not null).Distinct().ToArray();
            _client!.Settings["slang.additionalSearchPaths"] = directories;
            await _client.Configure(token);
        }
        await File.WriteAllTextAsync(path, projection.Source.Text, token);
        _projections[key] = projection;
        _identities.Clear();
        _client!.BeginDiagnostics(projection.Source.Document);
        if(previous is null)
            await _client.Notify("textDocument/didOpen", new { textDocument = new { uri = projection.Source.Document, languageId = "slang", version = projection.Version, text = projection.Source.Text } }, token);
        else
        {
            projection.Version=previous.Version+1;
            await _client.Notify("textDocument/didChange",new {textDocument=new {uri=projection.Source.Document,version=projection.Version},contentChanges=new[]{new {range=new RuneRange(new(0,0),previous.Source.Position(previous.Source.Text.Length)),text=projection.Source.Text}}},token);
        }
        await _client.Request("textDocument/documentSymbol", new { textDocument = new { uri = projection.Source.Document } }, token);
        return projection;
    }

    private async Task<Dictionary<RuneRange, SlangSymbolIdentity?>> Identities(SlangProjection projection, string name, CancellationToken token)
    {
        var key = projection.Source.Document + "#" + name;
        if (_identities.TryGetValue(key, out var cached)) return cached;
        var result = new Dictionary<RuneRange, SlangSymbolIdentity?>();
        foreach (var identifier in projection.Tokens.Where(item => item.Text == name))
        {
            var definitions = await _client!.Request("textDocument/definition", new { textDocument = new { uri = projection.Source.Document }, position = projection.Source.Position(identifier.Offset + Math.Min(1, identifier.Length)) }, token);
            SlangSymbolIdentity? identity = null;
            if (definitions.ValueKind == JsonValueKind.Array && definitions.GetArrayLength() == 1)
            {
                var location = definitions[0];
                var uri = location.GetProperty("uri").GetString()!;
                var range = ReadRange(location.GetProperty("range"));
                if (SlangSymbolIdentity.Normalize(uri) == SlangSymbolIdentity.Normalize(projection.Source.Document))
                {
                    var target = projection.Tokens.FirstOrDefault(item => item.Offset == projection.Source.Offset(range.Start) && item.Text == name);
                    if (target is not null) range = TokenRange(projection, target);
                }
                identity = new(SlangSymbolIdentity.Normalize(uri), range);
            }
            result[TokenRange(projection, identifier)] = identity;
        }
        _identities[key] = result;
        return result;
    }

    private async Task<bool> IsDeclaration(SlangProjection projection, RuneToken token, CancellationToken cancellationToken, bool localOnly = false)
    {
        var lexical = RuneLexer.Scan(new(projection.Source.Document, projection.Source.Text)).Tokens.Where(item => item.Kind is not (RuneTokenKind.Comment or RuneTokenKind.String)).ToArray();
        var index = Array.FindIndex(lexical, item => item.Offset == token.Offset);
        if (index < 1 || lexical[index - 1].Kind != RuneTokenKind.Identifier || lexical[index - 1].Text is "return" or "case" or "throw") return false;
        var hover = await _client!.Request("textDocument/hover", new { textDocument = new { uri = projection.Source.Document }, position = projection.Source.Position(token.Offset + Math.Min(1, token.Length)) }, cancellationToken);
        if (hover.ValueKind != JsonValueKind.Object || !hover.TryGetProperty("contents", out var contents)) return false;
        var description = contents.ToString();
        return description.Contains(token.Text, StringComparison.Ordinal) && (!localOnly || description.Contains("(local variable)", StringComparison.Ordinal) || description.Contains("(parameter)", StringComparison.Ordinal));
    }
    private static void ValidateName(string name)
    {
        if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$") || name.StartsWith("Rune", StringComparison.Ordinal) || name.StartsWith("_Rune", StringComparison.Ordinal) ||
            Regex.IsMatch(name, @"^(?:void|bool|u?int|half|float|double)(?:[1-4](?:x[1-4])?)?$") ||
            new[] { "return", "if", "else", "for", "while", "do", "switch", "case", "default", "struct", "class", "interface", "enum", "namespace", "typedef", "using", "import", "const", "static", "uniform", "in", "out", "inout", "true", "false", "break", "continue", "discard", "this", "sizeof" }.Contains(name))
            throw new ArgumentException("Invalid or reserved Slang identifier.");
    }
    private static bool HasPrototype(IReadOnlyList<RuneToken> tokens, string name)
    {
        var significant = tokens.Where(item => item.Kind is not (RuneTokenKind.Comment or RuneTokenKind.String)).ToArray();
        for (var index = 1; index + 1 < significant.Length; index++)
        {
            if (significant[index].Text != name || significant[index - 1].Kind != RuneTokenKind.Identifier || significant[index - 1].Text == "return" || significant[index + 1].Text != "(") continue;
            var depth = 1;
            var cursor = index + 2;
            for (; cursor < significant.Length && depth > 0; cursor++)
            { if (significant[cursor].Text == "(") depth++; else if (significant[cursor].Text == ")") depth--; }
            if (cursor < significant.Length && significant[cursor].Text == ";") return true;
        }
        return false;
    }
    private static void EnsureFormatter(string executable)
    {
        if (File.Exists(executable)) return;
        var names = OperatingSystem.IsWindows() && !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? new[] { executable, executable + ".exe" } : new[] { executable };
        if ((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(directory => names.Any(name => File.Exists(Path.Combine(directory, name))))) return;
        throw new FileNotFoundException("clang-format was not found. Configure rune.clangFormatPath.", executable);
    }
    internal static RuneToken? BodyAt(RuneEditorSnapshot syntax, RunePosition position)
    {
        var offset = syntax.Source.Offset(position);
        return syntax.Lexical.Tokens.FirstOrDefault(item => item.Kind == RuneTokenKind.EmbeddedSource && offset >= item.Offset && (offset < item.Offset + item.Length || offset == item.Offset + item.Length && offset == syntax.Source.Text.Length));
    }
    private static RuneRange TokenRange(SlangProjection projection, RuneToken token) => new(projection.Source.Position(token.Offset), projection.Source.Position(token.Offset + token.Length));
    internal static RuneRange ReadRange(JsonElement value) => new(ReadPosition(value.GetProperty("start")), ReadPosition(value.GetProperty("end")));
    private static RunePosition ReadPosition(JsonElement value) => new(value.GetProperty("line").GetInt32(), value.GetProperty("character").GetInt32());
    private static string IdentityUri(string value) => Path.IsPathFullyQualified(value) ? new Uri(value).AbsoluteUri : value;
    private async Task Reset()
    {
        if (_client is not null) await _client.DisposeAsync();
        _client = null;
        _projections.Clear();
        _identities.Clear();
    }
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await Reset();
            var resolved = Path.GetFullPath(_directory);
            var temporaryRoot = Path.GetFullPath(Path.GetTempPath());
            if (Path.GetDirectoryName(resolved)?.TrimEnd(Path.DirectorySeparatorChar) == temporaryRoot.TrimEnd(Path.DirectorySeparatorChar) &&
                Path.GetFileName(resolved).StartsWith("igdrasil-rune-slangd-", StringComparison.Ordinal) && Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
        finally { _gate.Release(); }
    }
}
