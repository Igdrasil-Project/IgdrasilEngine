using IgdrasilEngine.RuneTooling.Core.LanguageServices;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using IgdrasilEngine.RuneTooling.Backends.Slang;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Semantics;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>Standalone LSP 3.17 server with versioned unsaved snapshots and independently scheduled fast/deep diagnostics.</summary>
public sealed partial class RuneLanguageServer
{
    private readonly LspConnection connection;

    /// <summary>Creates a server on an existing stdio-compatible protocol connection.</summary>
    public RuneLanguageServer(LspConnection connection)
    {
        this.connection = connection;
    }

    private readonly ConcurrentDictionary<string, RuneOpenDocument> _documents = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _stateGate = new(1, 1), _fastGate = new(1, 1);
    private readonly ConcurrentDictionary<long, Task> _work = new();
    private long _nextWork;
    private RuneServerOptions _options = new();
    private RuneServerOptions _requestedOptions = new();
    private Task<RuneServerOptions>? _preparation;
    private CancellationTokenSource? _preparationCancellation;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _serverRequests = new();
    private bool _clientReady, _progressSupported, _snippetsSupported;
    private int _configurationVersion;
    private SlangAnalysisBackend? _backend;
    private readonly SlangLanguageService _slang = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _editorRequests = new();
    private bool _shutdown, _initialized;
    public int OpenDocumentCount => _documents.Count;

    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            while (await connection.ReadAsync(cancellationToken).ConfigureAwait(false) is { } message)
            {
                if (!message.TryGetProperty("method", out var methodValue))
                {
                    if (message.TryGetProperty("id", out var replyId) && replyId.ValueKind == JsonValueKind.String &&
                        _serverRequests.TryRemove(replyId.GetString()!, out var reply)) reply.TrySetResult(message);
                    continue;
                }

                var method = methodValue.GetString();
                var hasId = message.TryGetProperty("id", out var id);
                var parameters = message.TryGetProperty("params", out var value) ? value : default;
                if (method == "exit") return _shutdown ? 0 : 1;
                try
                {
                    if (_initialized && !_shutdown && hasId && method is "textDocument/formatting"
                            or "textDocument/definition" or "textDocument/references" or "textDocument/prepareRename"
                            or "textDocument/rename" or "textDocument/completion" or "completionItem/resolve"
                            or "textDocument/hover" or "textDocument/signatureHelp"
                            or "textDocument/semanticTokens/full" or "textDocument/codeAction")
                    {
                        StartEditorRequest(method, parameters, id, cancellationToken);
                        continue;
                    }

                    object? result = null;
                    switch (method)
                    {
                        case "initialize":
                            InitializeScroll(parameters);
                            InitializeProject(parameters);
                            _progressSupported = parameters.TryGetProperty("capabilities", out var capabilities) &&
                                                 capabilities.TryGetProperty("window", out var window) &&
                                                 window.TryGetProperty("workDoneProgress", out var supported) &&
                                                 supported.ValueKind == JsonValueKind.True;
                            _snippetsSupported =
                                parameters.TryGetProperty("capabilities", out var snippetCapabilities) &&
                                snippetCapabilities.TryGetProperty("textDocument", out var textCapabilities) &&
                                textCapabilities.TryGetProperty("completion", out var completionCapabilities) &&
                                completionCapabilities.TryGetProperty("completionItem", out var itemCapabilities) &&
                                itemCapabilities.TryGetProperty("snippetSupport", out var snippetSupport) &&
                                snippetSupport.ValueKind == JsonValueKind.True;
                            if (parameters.ValueKind == JsonValueKind.Object &&
                                parameters.TryGetProperty("initializationOptions", out var initialization))
                                Configure(initialization);
                            _initialized = true;
                            result = new
                            {
                                capabilities = new
                                {
                                    positionEncoding = "utf-16",
                                    textDocumentSync = new
                                        { openClose = true, change = 2, save = new { includeText = true } },
                                    completionProvider = new
                                    {
                                        resolveProvider = true,
                                        triggerCharacters = new[] { " ", "\"", ".", ":", "[", "(", ">" }
                                    },
                                    signatureHelpProvider = new
                                    {
                                        triggerCharacters = new[] { "(", "," }, retriggerCharacters = new[] { ",", ")" }
                                    },
                                    hoverProvider = true, codeActionProvider = true, documentSymbolProvider = true,
                                    workspaceSymbolProvider = true, documentFormattingProvider = true,
                                    definitionProvider = true, referencesProvider = true,
                                    renameProvider = new { prepareProvider = true },
                                    semanticTokensProvider = new
                                    {
                                        legend = new
                                        {
                                            tokenTypes = SlangSemanticTokens.Types,
                                            tokenModifiers = Array.Empty<string>()
                                        },
                                        full = true, range = false
                                    }
                                },
                                serverInfo = new { name = "Rune Language Server", version = "0.9.1" }
                            };
                            break;
                        case "initialized":
                            _clientReady = true;
                            PrepareTools();
                            break;
                        case "shutdown":
                            _shutdown = true;
                            foreach (var item in _documents.Values) item.Cancellation.Cancel();
                            break;
                        default:
                            if (!_initialized || _shutdown)
                            {
                                if (hasId) await Error(id, -32002, "Server is not initialized or has shut down.");
                                continue;
                            }

                            switch (method)
                            {
                                case "workspace/symbol": result = ProjectSymbols(parameters); break;
                                case "textDocument/didOpen": await Open(parameters); break;
                                case "textDocument/didChange": await Change(parameters); break;
                                case "textDocument/didSave": await Save(parameters); break;
                                case "textDocument/didClose": await Close(parameters); break;
                                case "workspace/didChangeWatchedFiles":
                                    lock (_scrollGate) _scrollWorkspace.Refresh();
                                    await RevalidateScroll();
                                    if (parameters.TryGetProperty("changes", out var changedFiles))
                                    {
                                        var comparer = OperatingSystem.IsWindows()
                                            ? StringComparer.OrdinalIgnoreCase
                                            : StringComparer.Ordinal;
                                        var paths = new HashSet<string>(comparer);
                                        foreach (var change in changedFiles.EnumerateArray())
                                            if (RuneDocumentPath.FromFileUri(change.GetProperty("uri").GetString()) is
                                                    { } path &&
                                                Path.GetExtension(path).ToLowerInvariant() is ".runemodule"
                                                    or ".runebase" or ".rune")
                                                paths.Add(path);
                                        CoreDiskChanged(paths);
                                        if (paths.Count > 0)
                                            foreach (var document in _documents.Values.Where(document =>
                                                         !ScrollWorkspace.IsScroll(document.Source.Document) &&
                                                         (document.Syntax?.Definition is { } definition
                                                             ? definition.DependencyPaths.Any(paths.Contains)
                                                             : document.Source.Text.Contains("Import ",
                                                                   StringComparison.Ordinal) ||
                                                               document.Source.Text.Contains("Extends ",
                                                                   StringComparison.Ordinal))).ToArray())
                                                await Replace(document.Source, document.Version, true);
                                    }

                                    break;
                                case "workspace/didChangeConfiguration":
                                    var settings = parameters.GetProperty("settings");
                                    if (settings.TryGetProperty("rune", out var rune)) settings = rune;
                                    Configure(settings);
                                    foreach (var document in _documents.Values.ToArray())
                                        await Replace(document.Source, document.Version, true);
                                    break;
                                case "textDocument/completion":
                                    result = Snapshot(parameters) is { } completion
                                        ? RuneEditorFeatures
                                            .Complete(GetSyntax(completion),
                                                Position(parameters.GetProperty("position"))).Select(item =>
                                                new
                                                {
                                                    label = item.Label, detail = item.Detail,
                                                    documentation = new
                                                        { kind = "markdown", value = item.Documentation },
                                                    kind = item.Kind, insertText = item.InsertText
                                                }).ToArray()
                                        : [];
                                    break;
                                case "textDocument/hover":
                                    var hover = Snapshot(parameters) is { } hoverDocument
                                        ? HoverRune(GetSyntax(hoverDocument),
                                            Position(parameters.GetProperty("position")))
                                        : null;
                                    result = hover is null
                                        ? null
                                        : new { contents = new { kind = "markdown", value = hover } };
                                    break;
                                case "textDocument/documentSymbol":
                                    result = Snapshot(parameters) is { } symbolDocument
                                        ? ScrollWorkspace.IsScroll(symbolDocument.Source.Document)
                                            ? ScrollWorkspace.Symbols(symbolDocument.Source)
                                            : RuneStructureServices.Symbols(symbolDocument.Source)
                                                .Select(CoreStructureSymbol).ToArray()
                                        : []; break;
                                case "textDocument/formatting":
                                    var formatting = Snapshot(parameters);
                                    var formatOptions = parameters.GetProperty("options");
                                    result = formatting is null
                                        ? []
                                        : RuneStructureServices.Format(formatting.Source,
                                            formatOptions.GetProperty("tabSize").GetInt32(),
                                            formatOptions.GetProperty("insertSpaces").GetBoolean());
                                    break;
                                case "textDocument/definition":
                                case "textDocument/references":
                                case "textDocument/prepareRename":
                                case "textDocument/rename":
                                    result = method == "textDocument/prepareRename"
                                        ? null
                                        :
                                        method == "textDocument/rename"
                                            ?
                                            throw new ArgumentException(
                                                "Rune rename requires complete embedded-language reference resolution.")
                                            : Navigate(method, parameters); break;
                                case "$/cancelRequest":
                                    if (_editorRequests.TryGetValue(parameters.GetProperty("id").GetRawText(),
                                            out var request)) request.Cancel();
                                    break;
                                default:
                                    if (hasId) await Error(id, -32601, "Method not found: " + method);
                                    continue;
                            }

                            break;
                    }

                    if (hasId)
                        await connection.SendAsync(new Dictionary<string, object?>
                            { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });
                }
                catch (Exception error) when (error is JsonException or KeyNotFoundException
                                                  or InvalidOperationException or ArgumentException)
                {
                    if (hasId) await Error(id, -32602, error.Message);
                    else if (_options.LogLevel != "off") Console.Error.WriteLine("Rune notification: " + error.Message);
                }
            }

            return _shutdown ? 0 : 1;
        }
        finally
        {
            _shutdown = true;
            _preparationCancellation?.Cancel();
            foreach (var item in _documents.Values) item.Cancellation.Cancel();
            foreach (var item in _editorRequests.Values) item.Cancel();
            try
            {
                await Task.WhenAll(_work.Values).WaitAsync(TimeSpan.FromSeconds(7));
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
            }

            foreach (var item in _documents.Values) item.Cancellation.Dispose();
            _documents.Clear();
            await _slang.DisposeAsync();
            _preparationCancellation?.Dispose();
        }
    }

    private Task Error(JsonElement id, int code, string message) =>
        connection.SendAsync(new { jsonrpc = "2.0", id, error = new { code, message } });

    private void PrepareTools()
    {
        _preparationCancellation?.Cancel();
        _preparationCancellation?.Dispose();
        var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        _preparationCancellation = cancellation;
        var preparationToken = cancellation.Token;
        var version = ++_configurationVersion;
        var requested = _requestedOptions;
        var progressToken = "rune-tools-" + version;
        var workId = Interlocked.Increment(ref _nextWork);
        _preparation = Task.Run(async () =>
        {
            var began = false;
            try
            {
                if (!requested.AutoDownloadTools) return requested;
                if (_progressSupported)
                {
                    var completion =
                        new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _serverRequests[progressToken] = completion;
                    await connection.SendAsync(new
                    {
                        jsonrpc = "2.0", id = progressToken, method = "window/workDoneProgress/create",
                        @params = new { token = progressToken }
                    });
                    try
                    {
                        var response = await completion.Task.WaitAsync(TimeSpan.FromSeconds(3), preparationToken);
                        if (!response.TryGetProperty("error", out _))
                        {
                            await connection.SendAsync(new
                            {
                                jsonrpc = "2.0", method = "$/progress",
                                @params = new
                                {
                                    token = progressToken,
                                    value = new
                                    {
                                        kind = "begin", title = "Preparing Rune shader tools", cancellable = false
                                    }
                                }
                            });
                            began = true;
                        }
                    }
                    catch (TimeoutException)
                    {
                    }
                    finally
                    {
                        _serverRequests.TryRemove(progressToken, out _);
                    }
                }

                var progress = new Progress<string>(message =>
                {
                    if (requested.LogLevel != "off") Console.Error.WriteLine("Rune tools: " + message);
                });
                await connection.SendAsync(new
                {
                    jsonrpc = "2.0", method = "window/logMessage",
                    @params = new
                        { type = 3, message = "Rune: preparing shader tools (installed tools or shared cache)." }
                });
                var paths = await new RuneToolchain().PrepareAsync(requested, progress, preparationToken);
                var resolved = requested with
                {
                    SlangCompilerPath = paths.SlangCompilerPath,
                    SlangLanguageServerPath = paths.SlangLanguageServerPath, ClangFormatPath = paths.ClangFormatPath
                };
                if (version != _configurationVersion || _shutdown)
                    throw new OperationCanceledException(preparationToken);
                _options = resolved;
                _backend = new(resolved.SlangCompilerPath, TimeSpan.FromMilliseconds(resolved.CompilationTimeout));
                await connection.SendAsync(new
                {
                    jsonrpc = "2.0", method = "window/logMessage",
                    @params = new { type = 3, message = "Rune shader tools are ready." }
                });
                return resolved;
            }
            catch (Exception error)
            {
                if (error is not OperationCanceledException && !_shutdown)
                    await connection.SendAsync(new
                    {
                        jsonrpc = "2.0", method = "window/showMessage",
                        @params = new
                        {
                            type = 1,
                            message = "Rune tools: " + error.Message +
                                      " Check network access or configure executable paths; restart Rune to retry."
                        }
                    });
                throw;
            }
            finally
            {
                if (began)
                    await connection.SendAsync(new
                    {
                        jsonrpc = "2.0", method = "$/progress",
                        @params = new
                        {
                            token = progressToken,
                            value = new { kind = "end", message = "Rune tool preparation finished." }
                        }
                    });
            }
        });
        _work[workId] = ObservePreparation(_preparation);
        _ = _work[workId].ContinueWith(_ => _work.TryRemove(workId, out var ignored), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static async Task ObservePreparation(Task<RuneServerOptions> task)
    {
        try
        {
            await task;
        }
        catch (Exception)
        {
        }
    }

    private Task<RuneServerOptions> Ready(CancellationToken token) =>
        _preparation?.WaitAsync(token) ?? Task.FromResult(_options);

    private void StartEditorRequest(string method, JsonElement parameters, JsonElement id,
        CancellationToken serverToken)
    {
        var document = method == "completionItem/resolve"
            ? parameters.TryGetProperty("data", out var resolveData) &&
              resolveData.TryGetProperty("runeDocument", out var resolveDocument)
                ? _documents.GetValueOrDefault(resolveDocument.GetString()!)
                : null
            : Snapshot(parameters);
        var sourceToken = document?.Cancellation.Token ?? serverToken;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(sourceToken, serverToken);
        var key = id.GetRawText();
        _editorRequests[key] = cancellation;
        var workId = Interlocked.Increment(ref _nextWork);
        var options = _options;
        var work = Task.Run(async () =>
        {
            try
            {
                object? result = method == "completionItem/resolve" ? parameters : null;
                if (document is not null)
                {
                    if (ScrollWorkspace.IsScroll(document.Source.Document))
                    {
                        lock (_scrollGate) result = ScrollRequest(method, document.Source, parameters);
                    }
                    else
                    {
                        var syntax = GetSyntax(document);
                        var assist = method is "textDocument/completion" or "textDocument/hover"
                            or "textDocument/signatureHelp" or "completionItem/resolve" or "textDocument/codeAction";
                        if (!assist) options = await Ready(cancellation.Token);
                        else if (_preparation is null || _preparation.IsCompletedSuccessfully)
                            options = await Ready(cancellation.Token);
                        else options = options with { SlangLanguageServices = false };
                        if (method == "textDocument/codeAction") result = CoreActions(document.Source, parameters);
                        else if (method == "textDocument/completion")
                        {
                            var position = Position(parameters.GetProperty("position"));
                            var fallback = RuneEditorFeatures.Complete(syntax, position).Select(Completion).ToArray();
                            if (options.SlangLanguageServices &&
                                SlangLanguageService.BodyAt(syntax, position) is not null)
                            {
                                try
                                {
                                    var native = await _slang.Complete(syntax, position, options, cancellation.Token);
                                    var labels = native.Select(item => item["label"]?.GetValue<string>())
                                        .ToHashSet(StringComparer.Ordinal);
                                    var prefix = syntax.Source.Line(position.Line)[..position.Character];
                                    var member = System.Text.RegularExpressions.Regex.IsMatch(prefix, @"\.\w*$");
                                    var snippets = member
                                        ? Array.Empty<JsonObject>()
                                        : SlangSyntaxFacts.Complete().Where(item => item.InsertTextFormat == 2)
                                            .Select(Completion);
                                    result = native
                                        .Concat(snippets.Where(item =>
                                            !labels.Contains(item["label"]?.GetValue<string>()))).Select(Snippets)
                                        .ToArray();
                                }
                                catch (Exception error) when (error is not OperationCanceledException)
                                {
                                    throw new InvalidOperationException(
                                        "Official Slang completion is unavailable: " + error.Message, error);
                                }
                            }
                            else result = CoreCompletion(document.Source, position, fallback);
                        }
                        else if (method == "textDocument/semanticTokens/full")
                            result = await CoreSemanticTokens(document.Source, syntax, options, cancellation.Token);
                        else if (method == "completionItem/resolve")
                            result = options.SlangLanguageServices
                                ? await _slang.ResolveCompletion(syntax, parameters, options, cancellation.Token)
                                : parameters;
                        else if (method is "textDocument/hover" or "textDocument/signatureHelp")
                        {
                            var position = Position(parameters.GetProperty("position"));
                            if (method == "textDocument/signatureHelp")
                                result = RuneEditorFeatures.SignatureHelp(syntax, position);
                            if (options.SlangLanguageServices &&
                                SlangLanguageService.BodyAt(syntax, position) is not null)
                                try
                                {
                                    result = await _slang.Describe(syntax, method, position, options,
                                        cancellation.Token);
                                }
                                catch (Exception error) when (error is not OperationCanceledException)
                                {
                                }

                            if (result is null && method == "textDocument/hover" &&
                                (HoverRune(syntax, position) ?? CoreHover(document.Source, position)) is { } hover)
                                result = new { contents = new { kind = "markdown", value = hover } };
                        }
                        else if (method == "textDocument/formatting")
                        {
                            var formatting = parameters.GetProperty("options");
                            var tabSize = formatting.GetProperty("tabSize").GetInt32();
                            var spaces = formatting.GetProperty("insertSpaces").GetBoolean();
                            result = options.SlangLanguageServices
                                ? await _slang.Format(syntax, tabSize, spaces, options, cancellation.Token)
                                : RuneStructureServices.Format(syntax.Source, tabSize, spaces);
                        }
                        else
                        {
                            var position = Position(parameters.GetProperty("position"));
                            if (options.SlangLanguageServices &&
                                SlangLanguageService.BodyAt(syntax, position) is not null)
                            {
                                var name = parameters.TryGetProperty("newName", out var newName)
                                    ? newName.GetString()
                                    : null;
                                var include = parameters.TryGetProperty("context", out var context) &&
                                              context.GetProperty("includeDeclaration").GetBoolean();
                                result = await _slang.Navigate(syntax, method, position, name, include, options,
                                    cancellation.Token);
                                if (method == "textDocument/rename" && result is IReadOnlyList<RuneTextEdit> edits)
                                    result = new
                                    {
                                        documentChanges = new[]
                                        {
                                            new
                                            {
                                                textDocument = new
                                                    { uri = document.Source.Document, version = document.Version },
                                                edits
                                            }
                                        }
                                    };
                            }

                            result ??= CoreNavigate(method, document.Source, position,
                                parameters.TryGetProperty("context", out var coreContext) &&
                                coreContext.TryGetProperty("includeDeclaration", out var coreInclude) &&
                                coreInclude.GetBoolean());
                            if (method is "textDocument/prepareRename" or "textDocument/rename")
                            {
                                if (result is null && method == "textDocument/rename")
                                    throw new ArgumentException(
                                        "Rune rename requires complete embedded-language reference resolution.");
                            }
                        }
                    }
                }

                cancellation.Token.ThrowIfCancellationRequested();
                if (document is not null && (!_documents.TryGetValue(document.Source.Document, out var current) ||
                                             !ReferenceEquals(document, current)))
                    await Error(id, -32801, "The Rune document changed during the operation.");
                else
                    await connection.SendAsync(new Dictionary<string, object?>
                        { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });
            }
            catch (OperationCanceledException)
            {
                await Error(id, -32800, "Rune/Slang request cancelled.");
            }
            catch (Exception error)
            {
                var hint = error is System.ComponentModel.Win32Exception or FileNotFoundException
                    ? " Check slangLanguageServerPath and clangFormatPath."
                    : "";
                await Error(id, -32803, "Rune/Slang: " + error.Message + hint);
            }
            finally
            {
                _editorRequests.TryRemove(key, out _);
                cancellation.Dispose();
            }
        });
        _work[workId] = work;
        _ = work.ContinueWith(_ => _work.TryRemove(workId, out var ignored), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    }

    private JsonObject Completion(RuneCompletionItem item)
    {
        var value = new JsonObject
        {
            ["label"] = item.Label, ["detail"] = item.Detail,
            ["documentation"] = new JsonObject { ["kind"] = "markdown", ["value"] = item.Documentation },
            ["kind"] = item.Kind, ["insertText"] = item.InsertText ?? item.Label,
            ["insertTextFormat"] = item.InsertTextFormat
        };
        return Snippets(value);
    }

    private JsonObject Snippets(JsonObject item)
    {
        if (!_snippetsSupported && item["insertTextFormat"]?.GetValue<int>() == 2)
        {
            item["insertTextFormat"] = 1;
            item["insertText"] = item["label"]?.GetValue<string>();
            if (item["textEdit"] is JsonObject edit) edit["newText"] = item["label"]?.GetValue<string>();
        }

        return item;
    }

    private object? Navigate(string method, JsonElement parameters)
    {
        var document = Snapshot(parameters);
        if (document is null) return null;
        return CoreNavigate(method, document.Source, Position(parameters.GetProperty("position")),
            parameters.TryGetProperty("context", out var context) &&
            context.TryGetProperty("includeDeclaration", out var include) && include.GetBoolean());
    }

    private static RunePosition Position(JsonElement value) => new(value.GetProperty("line").GetInt32(),
        value.GetProperty("character").GetInt32());

    private static object CoreStructureSymbol(RuneStructureSymbol symbol) => new
    {
        name = symbol.Name, kind = symbol.Kind, range = symbol.Range, selectionRange = symbol.SelectionRange,
        children = symbol.Children.Select(CoreStructureSymbol).ToArray()
    };

    private static object Symbol(RuneDocumentSymbol symbol) => new
    {
        name = symbol.Name, kind = symbol.Kind, range = symbol.Range, selectionRange = symbol.SelectionRange,
        children = symbol.Children.Select(Symbol).ToArray()
    };

    private RuneEditorSnapshot GetSyntax(RuneOpenDocument document) => CoreSnapshot(document.Source);

    private RuneOpenDocument? Snapshot(JsonElement parameters) =>
        _documents.GetValueOrDefault(parameters.GetProperty("textDocument").GetProperty("uri").GetString()!);

    private void Configure(JsonElement settings)
    {
        _requestedOptions = RuneServerOptions.Read(settings, _requestedOptions);
        _options = _requestedOptions;
        _backend = new(_options.SlangCompilerPath, TimeSpan.FromMilliseconds(_options.CompilationTimeout));
        if (_clientReady) PrepareTools();
    }

    private Task Open(JsonElement parameters)
    {
        var document = parameters.GetProperty("textDocument");
        return Replace(new(document.GetProperty("uri").GetString()!, document.GetProperty("text").GetString()!),
            document.GetProperty("version").GetInt32(), false);
    }

    private async Task Change(JsonElement parameters)
    {
        var previous = Snapshot(parameters);
        if (previous is null) return;
        var version = parameters.GetProperty("textDocument").GetProperty("version").GetInt32();
        if (version <= previous.Version) return;
        var source = previous.Source;
        foreach (var change in parameters.GetProperty("contentChanges").EnumerateArray())
        {
            var text = change.GetProperty("text").GetString()!;
            if (change.TryGetProperty("range", out var range))
                text = source.Replace(new(Position(range.GetProperty("start")), Position(range.GetProperty("end"))),
                    text);
            source = new(source.Document, text);
        }

        var affected = CoreAffectedUris(source);
        await Replace(source, version, false);
        await RefreshCoreDependents(affected);
    }

    private Task Save(JsonElement parameters)
    {
        var document = Snapshot(parameters);
        if (document is null) return Task.CompletedTask;
        var source = parameters.TryGetProperty("text", out var text)
            ? new RuneSourceText(document.Source.Document, text.GetString()!)
            : document.Source;
        return Replace(source, document.Version, true);
    }

    private async Task Replace(RuneSourceText source, int version, bool force, bool invalidateScroll = true)
    {
        RuneOpenDocument document;
        await _stateGate.WaitAsync();
        try
        {
            if (_documents.TryGetValue(source.Document, out var old))
            {
                if (!force && version <= old.Version) return;
                old.Cancellation.Cancel();
                old.Cancellation.Dispose();
            }

            document = new(source, version);
            if (old is not null) document.ExternalDiagnostics.UnionWith(old.ExternalDiagnostics);
            lock (_coreGate)
            {
                _documents[source.Document] = document;
                CoreUpdate(source);
            }
        }
        finally
        {
            _stateGate.Release();
        }

        var token = document.Cancellation.Token;
        var workId = Interlocked.Increment(ref _nextWork);
        var work = Analyze(document, token);
        _work[workId] = work;
        _ = work.ContinueWith(_ => _work.TryRemove(workId, out var ignored), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        if (invalidateScroll) await RevalidateScroll(source.Document);
    }

    private async Task Close(JsonElement parameters)
    {
        var uri = parameters.GetProperty("textDocument").GetProperty("uri").GetString()!;
        await _stateGate.WaitAsync();
        try
        {
            RuneOpenDocument? document;
            lock (_coreGate)
            {
                _documents.TryRemove(uri, out document);
                CoreClose(uri);
            }

            if (document is not null)
            {
                document.Cancellation.Cancel();
                document.Cancellation.Dispose();
                foreach (var external in document.ExternalDiagnostics.Where(external =>
                             !_documents.ContainsKey(external) &&
                             !_documents.Values.Any(other => other.ExternalDiagnostics.Contains(external))))
                    await connection.SendAsync(new
                    {
                        jsonrpc = "2.0", method = "textDocument/publishDiagnostics",
                        @params = new { uri = external, diagnostics = Array.Empty<object>() }
                    });
            }

            await connection.SendAsync(new
            {
                jsonrpc = "2.0", method = "textDocument/publishDiagnostics",
                @params = new { uri, diagnostics = Array.Empty<object>() }
            });
        }
        finally
        {
            _stateGate.Release();
        }

        lock (_scrollGate) _scrollWorkspace.Refresh();
        await RevalidateScroll();
        var cleanupId = Interlocked.Increment(ref _nextWork);
        var cleanup = Task.Run(async () =>
        {
            try
            {
                await _slang.Close(uri);
            }
            catch (Exception error)
            {
                if (_options.LogLevel == "verbose") Console.Error.WriteLine("Rune Slang close: " + error.Message);
            }
        });
        _work[cleanupId] = cleanup;
        _ = cleanup.ContinueWith(_ => _work.TryRemove(cleanupId, out var ignored), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task Analyze(RuneOpenDocument document, CancellationToken cancellationToken)
    {
        try
        {
            if (ScrollWorkspace.IsScroll(document.Source.Document))
            {
                await AnalyzeScroll(document, cancellationToken);
                return;
            }

            await Task.Delay(Math.Min(30, _options.DiagnosticDebounce), cancellationToken);
            await _fastGate.WaitAsync(cancellationToken);
            RuneEditorSnapshot syntax;
            try
            {
                syntax = await Task.Run(() => CoreSnapshot(document.Source), cancellationToken);
                document.Syntax = syntax;
            }
            finally
            {
                _fastGate.Release();
            }

            IReadOnlyList<RuneDiagnostic> fast = syntax.Diagnostics;
            document.LatestDiagnostics = fast;
            await Publish(document, fast, cancellationToken);
            if (_options.LogLevel == "verbose")
                Console.Error.WriteLine(
                    $"Rune fast analysis: {document.Source.Document}, version {document.Version}, {fast.Count} diagnostics.");
            if (fast.Any(item => item.Severity == RuneDiagnosticSeverity.Error)) return;
            try
            {
                await Ready(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception error)
            {
                await Publish(document,
                    fast.Append(new RuneDiagnostic("RUNE3100", RuneDiagnosticSeverity.Information,
                        "Shader tools are not ready: " + error.Message, document.Source.Document,
                        document.Source.LineRange(0))).ToArray(), cancellationToken);
                return;
            }

            await Task.Delay(_options.DiagnosticDebounce, cancellationToken);
            var deep = new List<RuneDiagnostic>();
            if (_options.SlangDiagnostics)
            {
                var backend = _backend ??= new(_options.SlangCompilerPath,
                    TimeSpan.FromMilliseconds(_options.CompilationTimeout));
                deep.AddRange(await backend.AnalyzeAsync(syntax, cancellationToken));
            }

            if (_options.SlangLanguageServices)
                try
                {
                    deep.AddRange(await _slang.Analyze(syntax, _options, cancellationToken));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception error)
                {
                    deep.Add(new("RUNE3000", RuneDiagnosticSeverity.Information,
                        "Embedded Slang service unavailable: " + error.Message, syntax.Source.Document,
                        syntax.Source.LineRange(0)));
                }

            document.LatestDiagnostics = fast.Concat(deep).ToArray();
            await Publish(document, document.LatestDiagnostics, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (_options.LogLevel != "off") Console.Error.WriteLine("Rune analysis: " + error.Message);
            await Publish(document,
            [
                new("RUNE9000", RuneDiagnosticSeverity.Error, error.Message, document.Source.Document,
                    document.Source.LineRange(0))
            ], cancellationToken);
        }
    }

    private async Task Publish(RuneOpenDocument document, IReadOnlyList<RuneDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        await _stateGate.WaitAsync();
        try
        {
            if (cancellationToken.IsCancellationRequested ||
                !_documents.TryGetValue(document.Source.Document, out var current) ||
                !ReferenceEquals(current, document)) return;

            object Message(RuneDiagnostic item) => new
            {
                range = item.Range, severity = (int)item.Severity, code = item.Code,
                source = item.IsGenerated ? "Rune/Slang generated" : "Rune", message = item.Message,
                relatedInformation = item.Related.Select(related => new
                        { location = new { uri = related.Document, range = related.Range }, message = related.Message })
                    .ToArray(),
                data = new { document = item.Document, isGenerated = item.IsGenerated }
            };

            var root = diagnostics.Where(item => item.Document == document.Source.Document).ToList();
            var externalGroups = diagnostics.Where(item => item.Document != document.Source.Document)
                .GroupBy(item => item.Document).ToArray();
            foreach (var group in externalGroups)
            {
                foreach (var item in group)
                    root.Add(item with
                    {
                        Document = document.Source.Document, Range = document.Source.LineRange(0),
                        Message = "External source: " + item.Message,
                        Related = item.Related.Append(new RuneRelatedLocation(item.Document, item.Range,
                            "Original compiler diagnostic location.")).ToArray()
                    });
                if (_documents.ContainsKey(group.Key))
                    continue; // An open external document owns its unsaved diagnostic snapshot.
                await connection.SendAsync(new
                {
                    jsonrpc = "2.0", method = "textDocument/publishDiagnostics",
                    @params = new { uri = group.Key, diagnostics = group.Select(Message).ToArray() }
                });
            }

            var active = externalGroups.Select(group => group.Key).Where(uri => !_documents.ContainsKey(uri))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var stale in document.ExternalDiagnostics.Except(active).Where(uri =>
                         !_documents.ContainsKey(uri) && !_documents.Values.Any(other =>
                             !ReferenceEquals(other, document) && other.ExternalDiagnostics.Contains(uri))))
                await connection.SendAsync(new
                {
                    jsonrpc = "2.0", method = "textDocument/publishDiagnostics",
                    @params = new { uri = stale, diagnostics = Array.Empty<object>() }
                });
            document.ExternalDiagnostics.Clear();
            document.ExternalDiagnostics.UnionWith(active);
            await connection.SendAsync(new
            {
                jsonrpc = "2.0", method = "textDocument/publishDiagnostics",
                @params = new
                {
                    uri = document.Source.Document, version = document.Version,
                    diagnostics = root.Select(Message).ToArray()
                }
            });
        }
        finally
        {
            _stateGate.Release();
        }
    }
}


