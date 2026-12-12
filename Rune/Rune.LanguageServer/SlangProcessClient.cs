using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>Isolated stdio slangd client. Protocol pumping never waits for an editor request.</summary>
internal sealed class SlangProcessClient : IAsyncDisposable
{
    private readonly Process _process;
    private readonly LspConnection _connection;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly Task _reader, _stderr;
    private long _nextId;
    internal ConcurrentDictionary<string, object?> Settings { get; } = new();
    internal bool IsAlive => !_process.HasExited;

    internal SlangProcessClient(string executable, string clangFormat)
    {
        var start = new ProcessStartInfo(executable) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        // Rune owns diagnostic scheduling through slangc; slangd supplies semantic identities and formatting.
        start.ArgumentList.Add("-periodic-diagnostic-update");
        start.ArgumentList.Add("false");
        _process = Process.Start(start) ?? throw new InvalidOperationException("Could not start slangd.");
        _connection = new(_process.StandardOutput.BaseStream, _process.StandardInput.BaseStream);
        Settings["slang.format.clangFormatLocation"] = clangFormat;
        Settings["slang.format.clangFormatStyle"] = "{BasedOnStyle: Microsoft, ColumnLimit: 100}";
        Settings["slang.format.clangFormatFallbackStyle"] = "Microsoft";
        Settings["slang.format.allowLineBreakChangesInRangeFormatting"] = true;
        Settings["slang.predefinedMacros"] = Array.Empty<string>();
        Settings["slang.additionalSearchPaths"] = Array.Empty<string>();
        Settings["slang.searchInAllWorkspaceDirectories"] = false;
        _reader = Pump();
        _stderr = DrainErrors();
    }

    internal Task Notify(string method, object parameters, CancellationToken token) => _connection.SendAsync(new { jsonrpc = "2.0", method, @params = parameters }, token);

    internal async Task<JsonElement> Request(string method, object parameters, CancellationToken token)
    {
        var id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;
        try
        {
            await _connection.SendAsync(new { jsonrpc = "2.0", id, method, @params = parameters }, token);
            var message = await completion.Task.WaitAsync(token);
            if (message.TryGetProperty("error", out var error)) throw new InvalidOperationException("slangd: " + error.GetProperty("message").GetString());
            return message.GetProperty("result");
        }
        finally { _pending.TryRemove(id, out _); }
    }

    internal async Task Initialize(string directory, CancellationToken token)
    {
        await Request("initialize", new { processId = Environment.ProcessId, rootUri = new Uri(directory + Path.DirectorySeparatorChar).AbsoluteUri, capabilities = new { workspace = new { configuration = true }, textDocument = new { publishDiagnostics = new { relatedInformation = true, versionSupport = true } }, general = new { positionEncodings = new[] { "utf-16" } } } }, token);
        await Notify("initialized", new { }, token);
    }

    private async Task Pump()
    {
        try
        {
            while (await _connection.ReadAsync(_lifetime.Token) is { } message)
            {
                if (message.TryGetProperty("method", out var method))
                {
                    if (message.TryGetProperty("id", out var requestId))
                    {
                        object? result = null;
                        if (method.GetString() == "workspace/configuration")
                            result = message.GetProperty("params").GetProperty("items").EnumerateArray().Select(item => Settings.GetValueOrDefault(item.GetProperty("section").GetString()!)).ToArray();
                        await _connection.SendAsync(new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = requestId, ["result"] = result }, _lifetime.Token);
                    }
                }
                else if (message.TryGetProperty("id", out var id) && id.TryGetInt64(out var number) && _pending.TryGetValue(number, out var completion)) completion.TrySetResult(message);
            }
            throw new EndOfStreamException("slangd closed its protocol stream.");
        }
        catch (Exception error)
        {
            foreach (var completion in _pending.Values) completion.TrySetException(error);
        }
    }

    private async Task DrainErrors()
    {
        var buffer = new char[2048];
        try { while (await _process.StandardError.ReadAsync(buffer, _lifetime.Token) > 0) { } }
        catch (OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        _lifetime.Cancel();
        try { if (!_process.HasExited) _process.Kill(true); } catch (InvalidOperationException) { }
        try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); } catch (TimeoutException) { }
        await Task.WhenAll(_reader, _stderr);
        _process.Dispose();
        _lifetime.Dispose();
    }
}
