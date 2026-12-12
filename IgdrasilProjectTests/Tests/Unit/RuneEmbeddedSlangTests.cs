using System.Diagnostics;
using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.LanguageServer;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
[NonParallelizable]
public class RuneEmbeddedSlangTests
{
    private Process _process = null!;
    private LspConnection _client = null!;
    private CancellationTokenSource _timeout = null!;
    private Task<string> _errors = null!;
    private int _id;
    private string _root = "";
    private const string Uri = "untitled:embedded.rune";
    private const string Text = """"
        Shader "Embedded"
        {
            Properties
            {
                Float Gain = 1
            }
            Pass "First"
            {
                Draw Fullscreen
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    struct Inputs { float unusedField; };
                    float helper(float value) { return value * Gain; }
                    int helper(int value) { return value + 1; }
                    float4 main(float2 uv : TEXCOORD0) : SV_Target
                    {
                        /*🚀*/ float local = helper(uv.x);
                        { float local = 2; local += 1; }
                        float unused = 3;
                        // local helper: comments are not references
                        return float4(local + helper(1),0,0,1);
                    }
                """
            }
            Pass "Second"
            {
                Draw Fullscreen
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    float4 main(float2 uv : TEXCOORD0) : SV_Target { float local = uv.x; return float4(local,0,0,1); }
                """
            }
        }
        """";

    [SetUp]
    public async Task Start()
    {
        _process = null!;
        var remote = Environment.GetEnvironmentVariable("RUNE_TEST_SERVER_COMMAND");
        var compiler = Environment.GetEnvironmentVariable("RUNE_TEST_REMOTE_SLANGC") ?? Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        var slangd = Environment.GetEnvironmentVariable("RUNE_TEST_REMOTE_SLANGD") ?? Environment.GetEnvironmentVariable("RUNE_TEST_SLANGD") ?? (compiler is null ? "" : Path.Combine(Path.GetDirectoryName(compiler)!, "slangd" + (OperatingSystem.IsWindows() ? ".exe" : "")));
        if (remote is null && !File.Exists(slangd)) Assert.Ignore("Set RUNE_TEST_SLANGD or IGDRASIL_TEST_SLANGC to exercise the real Slang language service.");
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "Rune", "Rune.LanguageServer"))) root = root.Parent;
        Assert.That(root, Is.Not.Null);
        _root = root!.FullName;
        var command = remote is null ? new[] { "dotnet", Path.Combine(root!.FullName, "Rune", "Rune.LanguageServer", "bin", "Release", "net8.0", "Rune.LanguageServer.dll") } : JsonSerializer.Deserialize<string[]>(remote)!;
        var start = new ProcessStartInfo(command[0]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in command.Skip(1)) start.ArgumentList.Add(argument);
        _process = Process.Start(start)!;
        _errors = _process.StandardError.ReadToEndAsync();
        _client = new(_process.StandardOutput.BaseStream, _process.StandardInput.BaseStream);
        _timeout = new(TimeSpan.FromSeconds(20));
        _id = 0;
        await Request("initialize", new { capabilities = new { textDocument = new { completion = new { completionItem = new { snippetSupport = true } } } }, initializationOptions = new { autoDownloadTools = false, slangCompilerPath = compiler ?? "slangc", slangLanguageServerPath = slangd, clangFormatPath = Environment.GetEnvironmentVariable("RUNE_TEST_REMOTE_CLANG_FORMAT") ?? Environment.GetEnvironmentVariable("RUNE_TEST_CLANG_FORMAT") ?? "clang-format", slangDiagnostics = false, slangLanguageServices = true, staticAnalysis = false, diagnosticDebounce = 30, compilationTimeout = 15000 } });
        await Notify("initialized", new { });
        await Notify("textDocument/didOpen", new { textDocument = new { uri = Uri, languageId = "rune", version = 1, text = Text } });
    }

    [TearDown]
    public async Task Stop()
    {
        if (_process is null) return;
        if (_timeout.IsCancellationRequested) { _timeout.Dispose(); _timeout = new(TimeSpan.FromSeconds(10)); }
        try
        {
            await Request("shutdown", new { });
            await Notify("exit", new { });
            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.That(_process.ExitCode, Is.Zero, await _errors);
        }
        finally
        {
            if (!_process.HasExited) _process.Kill(true);
            _process.Dispose();
            _timeout.Dispose();
            if (_errors.IsCompleted) _errors.Dispose();
        }
    }

    [Test]
    public async Task LocalReferencesAndRenameRespectShadowingAndOtherStages()
    {
        var position = Position("local + helper");
        var definition = await Request("textDocument/definition", new { textDocument = new { uri = Uri }, position });
        var source = new RuneSourceText(Uri, Text);
        Assert.That(definition[0].GetProperty("uri").GetString(), Is.EqualTo(Uri));
        Assert.That(ReadRange(definition[0].GetProperty("range")).Start, Is.EqualTo(Position("local = helper")));
        var references = await Request("textDocument/references", new { textDocument = new { uri = Uri }, position, context = new { includeDeclaration = true } });
        Assert.That(references.GetArrayLength(), Is.EqualTo(2));
        var prepare = await Request("textDocument/prepareRename", new { textDocument = new { uri = Uri }, position });
        Assert.That(prepare.GetProperty("placeholder").GetString(), Is.EqualTo("local"));
        var renamed = await Rename(position, "amount");
        Assert.That(renamed, Does.Contain("float amount = helper(uv.x)"));
        Assert.That(renamed, Does.Contain("return float4(amount + helper(1)"));
        Assert.That(renamed, Does.Contain("{ float local = 2; local += 1; }"));
        Assert.That(renamed, Does.Contain("// local helper"));
        Assert.That(renamed, Does.Contain("float local = uv.x"));
        var declarationRename = await Rename(Position("unused = 3"), "notUsed");
        Assert.That(declarationRename, Does.Contain("float notUsed = 3"));
    }

    [Test]
    public async Task FunctionRenameResolvesOverloadsAndDeclarations()
    {
        var renamed = await Rename(Position("helper(uv.x)"), "scaleValue");
        Assert.That(renamed, Does.Contain("float scaleValue(float value)"));
        Assert.That(renamed, Does.Contain("local = scaleValue(uv.x)"));
        Assert.That(renamed, Does.Contain("int helper(int value)"));
        Assert.That(renamed, Does.Contain("helper(1)"));
        var fromDeclaration = await Rename(Position("helper(float value)"), "scaleValue");
        Assert.That(fromDeclaration, Is.EqualTo(renamed));
        var invalid = await RawRequest("textDocument/rename", new { textDocument = new { uri = Uri }, position = Position("helper(uv.x)"), newName = "local" });
        Assert.That(invalid.TryGetProperty("error", out _), Is.True);
    }

    [Test]
    public async Task CompactArithmeticPreservesSymbolBoundaries()
    {
        var text = Text.Replace("local + helper(1)", "1-local + helper(1)");
        await Notify("textDocument/didChange", new { textDocument = new { uri = Uri, version = 2 }, contentChanges = new[] { new { text } } });
        var position = new RuneSourceText(Uri, text).Position(text.IndexOf("1-local", StringComparison.Ordinal) + 2);
        var references = await Request("textDocument/references", new { textDocument = new { uri = Uri }, position, context = new { includeDeclaration = true } });
        Assert.That(references.GetArrayLength(), Is.EqualTo(2));
    }

    [Test]
    public async Task SeparateFunctionPrototypesDoNotProducePartialRename()
    {
        var text = Text.Replace("float helper(float value) {", "float helper(float value);\nfloat helper(float value) {");
        await Notify("textDocument/didChange", new { textDocument = new { uri = Uri, version = 2 }, contentChanges = new[] { new { text } } });
        var position = new RuneSourceText(Uri, text).Position(text.IndexOf("helper(uv.x)", StringComparison.Ordinal));
        var result = await RawRequest("textDocument/rename", new { textDocument = new { uri = Uri }, position, newName = "changed" });
        Assert.That(result.GetProperty("error").GetProperty("message").GetString(), Does.Contain("prototype"));
    }

    [Test]
    public async Task SlangFormatterReformatsBodiesAndRemainsIdempotent()
    {
        var edits = await Request("textDocument/formatting", new { textDocument = new { uri = Uri }, options = new { tabSize = 4, insertSpaces = true } });
        var formatted = Apply(Text, edits);
        Assert.That(formatted.Replace("\r\n", "\n"), Does.Contain("float helper(float value)\n"));
        Assert.That(formatted, Does.Contain("float4(local + helper(1), 0, 0, 1)"));
        Assert.That(RuneSyntaxAnalyzer.Analyze(new(Uri, formatted)).Diagnostics, Is.Empty);
        await Notify("textDocument/didChange", new { textDocument = new { uri = Uri, version = 2 }, contentChanges = new[] { new { text = formatted } } });
        var repeated = await Request("textDocument/formatting", new { textDocument = new { uri = Uri }, options = new { tabSize = 4, insertSpaces = true } });
        Assert.That(repeated.GetArrayLength(), Is.Zero);
    }

    [TestCase("diffuse.rune")]
    [TestCase("lit.rune")]
    [TestCase("ssr-effect.rune")]
    [TestCase("sscs-effect.rune")]
    [TestCase("unlit.rune")]
    [TestCase("compute.rune")]
    public async Task FormattingExistingShadersPreservesAuthoredTokens(string name)
    {
        var source = File.ReadAllText(Path.Combine(_root, "Rune", "Tests", "Assets", name));
        await Notify("textDocument/didChange", new { textDocument = new { uri = Uri, version = 2 }, contentChanges = new[] { new { text = source } } });
        var edits = await Request("textDocument/formatting", new { textDocument = new { uri = Uri }, options = new { tabSize = 4, insertSpaces = true } });
        var formatted = Apply(source, edits);
        var before = RuneSyntaxAnalyzer.Analyze(new(Uri, source));
        var after = RuneSyntaxAnalyzer.Analyze(new(Uri, formatted));
        Assert.That(after.Diagnostics, Is.Empty);
        Assert.That(Tokens(after), Is.EqualTo(Tokens(before)), "Formatting must preserve shader expressions, literals and declaration order.");
        static IEnumerable<string> Tokens(RuneSyntaxResult syntax) => syntax.Lexical.Tokens.Where(item => item.Kind == RuneTokenKind.EmbeddedSource)
            .SelectMany(body => RuneLexer.Scan(new("untitled:body", body.Text)).Tokens).Where(item => item.Kind != RuneTokenKind.Comment).Select(item => item.Text);
    }

    [Test]
    public async Task StaticAnalysisReportsUnusedLocalsWithoutConfusingShadowedUses()
    {
        await Notify("workspace/didChangeConfiguration", new { settings = new { rune = new { staticAnalysis = true } } });
        while (true)
        {
            var message = (await _client.ReadAsync(_timeout.Token))!.Value;
            if (!message.TryGetProperty("method", out var method) || method.GetString() != "textDocument/publishDiagnostics") continue;
            var diagnostics = message.GetProperty("params").GetProperty("diagnostics");
            if (!diagnostics.EnumerateArray().Any(item => item.GetProperty("code").GetString() == "SLANG3001")) continue;
            var hints = diagnostics.EnumerateArray().Where(item => item.GetProperty("code").GetString() == "SLANG3001").ToArray();
            Assert.That(hints.Any(item => item.GetProperty("message").GetString()!.Contains("'unused'", StringComparison.Ordinal)), Is.True);
            Assert.That(hints.Any(item => item.GetProperty("message").GetString()!.Contains("'local'", StringComparison.Ordinal)), Is.False);
            Assert.That(hints.Any(item => item.GetProperty("message").GetString()!.Contains("'unusedField'", StringComparison.Ordinal)), Is.False);
            break;
        }
    }

    [Test]
    public async Task StaticCompilerDiagnosticsClearAfterAnEdit()
    {
        await Notify("workspace/didChangeConfiguration", new { settings = new { rune = new { slangDiagnostics = true } } });
        var invalid = Text.Replace("float unused = 3;", "float unused = UnknownStaticInput;");
        Assert.That(invalid, Does.Contain("UnknownStaticInput"));
        await Notify("textDocument/didChange", new { textDocument = new { uri = Uri, version = 2 }, contentChanges = new[] { new { text = invalid } } });
        while (true)
        {
            var message = (await _client.ReadAsync(_timeout.Token))!.Value;
            if (!message.TryGetProperty("method", out var method) || method.GetString() != "textDocument/publishDiagnostics") continue;
            var diagnostics = message.GetProperty("params").GetProperty("diagnostics");
            Assert.That(diagnostics.EnumerateArray().Any(item => item.GetProperty("code").GetString() == "RUNE3000"), Is.False, diagnostics.ToString());
            var error = diagnostics.EnumerateArray().FirstOrDefault(item => item.GetProperty("code").GetString()!.StartsWith("SLANG", StringComparison.Ordinal) && item.GetProperty("severity").GetInt32() == 1);
            if (error.ValueKind == JsonValueKind.Undefined) continue;
            var expected = new RuneSourceText(Uri, invalid).Position(invalid.IndexOf("UnknownStaticInput", StringComparison.Ordinal));
            Assert.That(ReadRange(error.GetProperty("range")).Start, Is.EqualTo(expected));
            break;
        }
        await Notify("textDocument/didChange", new { textDocument = new { uri = Uri, version = 3 }, contentChanges = new[] { new { text = Text } } });
        var definition = await Request("textDocument/definition", new { textDocument = new { uri = Uri }, position = Position("local + helper") });
        Assert.That(definition[0].GetProperty("uri").GetString(), Is.EqualTo(Uri));
    }

    [Test]
    public async Task CancelledReferencesDoNotBlockTheNextRequest()
    {
        var id = ++_id;
        await _client.SendAsync(new { jsonrpc = "2.0", id, method = "textDocument/references", @params = new { textDocument = new { uri = Uri }, position = Position("local + helper"), context = new { includeDeclaration = true } } });
        await Notify("$/cancelRequest", new { id });
        while (true)
        {
            var message = (await _client.ReadAsync(_timeout.Token))!.Value;
            if (!message.TryGetProperty("id", out var received) || received.GetInt32() != id) continue;
            Assert.That(message.GetProperty("error").GetProperty("code").GetInt32(), Is.EqualTo(-32800));
            break;
        }
        var definition = await Request("textDocument/definition", new { textDocument = new { uri = Uri }, position = Position("local + helper") });
        Assert.That(definition[0].GetProperty("uri").GetString(), Is.EqualTo(Uri));
    }

    [Test]
    public async Task EmbeddedCompletionHoverAndSignatureUseCompilerTypes()
    {
        var completions = await Request("textDocument/completion", new { textDocument = new { uri = Uri }, position = Position("helper(uv.x)") });
        Assert.That(completions.EnumerateArray().Any(item => item.GetProperty("label").GetString() == "vk::binding"), Is.True);
        var helper = completions.EnumerateArray().FirstOrDefault(item => item.GetProperty("label").GetString()!.StartsWith("helper", StringComparison.Ordinal) && item.TryGetProperty("data", out _));
        Assert.That(helper.ValueKind, Is.EqualTo(JsonValueKind.Object), completions.ToString());
        var resolved = await Request("completionItem/resolve", helper);
        Assert.That(resolved.ToString(), Does.Contain("helper"));
        var hover = await Request("textDocument/hover", new { textDocument = new { uri = Uri }, position = Position("local + helper") });
        Assert.That(hover.ToString(), Does.Contain("float"));
        Assert.That(hover.ToString(), Does.Not.Contain("igdrasil-rune-slangd-"));
        var source = new RuneSourceText(Uri, Text);
        var signature = await Request("textDocument/signatureHelp", new { textDocument = new { uri = Uri }, position = source.Position(Text.IndexOf("helper(uv.x)", StringComparison.Ordinal) + "helper(".Length) });
        Assert.That(signature.GetProperty("signatures").GetArrayLength(), Is.GreaterThan(0));
        Assert.That(signature.ToString(), Does.Contain("value"));
        var members = await Request("textDocument/completion", new { textDocument = new { uri = Uri }, position = source.Position(Text.IndexOf("helper(uv.x)", StringComparison.Ordinal) + "helper(uv.".Length) });
        Assert.That(members.EnumerateArray().Any(item => item.GetProperty("label").GetString() == "x" && item.TryGetProperty("data", out _)), Is.True, members.ToString());
    }

    private async Task<string> Rename(RunePosition position, string name)
    {
        var edit = await Request("textDocument/rename", new { textDocument = new { uri = Uri }, position, newName = name });
        var change = edit.GetProperty("documentChanges")[0];
        Assert.That(change.GetProperty("textDocument").GetProperty("version").GetInt32(), Is.EqualTo(1));
        return Apply(Text, change.GetProperty("edits"));
    }
    private static RunePosition Position(string text) => new RuneSourceText(Uri, Text).Position(Text.IndexOf(text, StringComparison.Ordinal));
    private Task Notify(string method, object parameters) => _client.SendAsync(new { jsonrpc = "2.0", method, @params = parameters });
    private async Task<JsonElement> Request(string method, object parameters)
    {
        var response = await RawRequest(method, parameters);
        Assert.That(response.TryGetProperty("error", out var error), Is.False, error.ToString());
        return response.GetProperty("result");
    }
    private async Task<JsonElement> RawRequest(string method, object parameters)
    {
        var id = ++_id;
        await _client.SendAsync(new { jsonrpc = "2.0", id, method, @params = parameters });
        while (true)
        {
            var message = (await _client.ReadAsync(_timeout.Token))!.Value;
            if (message.TryGetProperty("id", out var received) && received.GetInt32() == id) return message;
        }
    }
    private static RuneRange ReadRange(JsonElement value) => new(new(value.GetProperty("start").GetProperty("line").GetInt32(), value.GetProperty("start").GetProperty("character").GetInt32()), new(value.GetProperty("end").GetProperty("line").GetInt32(), value.GetProperty("end").GetProperty("character").GetInt32()));
    private static string Apply(string text, JsonElement edits)
    {
        var source = new RuneSourceText(Uri, text);
        foreach (var edit in edits.EnumerateArray().OrderByDescending(item => source.Offset(ReadRange(item.GetProperty("range")).Start)))
        {
            var range = ReadRange(edit.GetProperty("range"));
            text = text[..source.Offset(range.Start)] + edit.GetProperty("newText").GetString() + text[source.Offset(range.End)..];
        }
        return text;
    }
}
