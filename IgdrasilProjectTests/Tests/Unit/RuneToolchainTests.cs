using System.IO.Compression;
using System.IO.Pipes;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.LanguageServer;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneToolchainTests
{
    private string _cache = "";
    [SetUp] public void Setup() => _cache = Path.Combine(Path.GetTempPath(), "rune-tools-test-" + Guid.NewGuid().ToString("N"));
    [TearDown] public void Cleanup() { if (Directory.Exists(_cache)) Directory.Delete(_cache, true); }

    [Test]
    public async Task VerifiedArchiveIsSharedAndReusedWithoutNetwork()
    {
        var bytes = Archive("bin/tool", "tool bytes");
        using var handler = new RuneToolDownloadHandler(bytes);
        using var http = new HttpClient(handler);
        var installer = new RuneToolchain(http);
        var asset = Asset(bytes);
        var options = new RuneServerOptions { ToolchainCachePath = _cache };
        var roots = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => installer.InstallAsync(asset, options, null, CancellationToken.None)));
        Assert.That(roots.Distinct().Count(), Is.EqualTo(1));
        Assert.That(handler.Requests, Is.EqualTo(1));
        Assert.That(await File.ReadAllTextAsync(Path.Combine(roots[0], "bin/tool")), Is.EqualTo("tool bytes"));
        Assert.That(await installer.InstallAsync(asset, options with { AutoDownloadTools = false }, null, CancellationToken.None), Is.EqualTo(roots[0]));
        Assert.That(handler.Requests, Is.EqualTo(1));
    }

    [TestCase("../outside")]
    [TestCase("/absolute")]
    [TestCase("bin/../../outside")]
    [TestCase("C:/outside")]
    public void ArchivePathsCannotEscapeTheCache(string path)
    {
        var bytes = Archive(path, "bad");
        using var handler = new RuneToolDownloadHandler(bytes);
        using var http = new HttpClient(handler);
        Assert.ThrowsAsync<InvalidDataException>((Func<Task>)(async () => await new RuneToolchain(http).InstallAsync(Asset(bytes), new() { ToolchainCachePath = _cache }, null, CancellationToken.None)));
        Assert.That(Directory.EnumerateFiles(_cache, ".complete.json", SearchOption.AllDirectories), Is.Empty);
        Assert.That(Directory.EnumerateDirectories(_cache, ".staging-*"), Is.Empty);
    }

    [Test]
    public void ChecksumFailureNeverCommitsAnInstallation()
    {
        var bytes = Archive("bin/tool", "bad");
        using var handler = new RuneToolDownloadHandler(bytes);
        using var http = new HttpClient(handler);
        Assert.ThrowsAsync<InvalidDataException>((Func<Task>)(async () => await new RuneToolchain(http).InstallAsync(Asset(bytes) with { Sha256 = new string('0',64) }, new() { ToolchainCachePath = _cache }, null, CancellationToken.None)));
        Assert.That(Directory.EnumerateFiles(_cache, ".complete.json", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public void MissingExplicitExecutableIsNotSilentlyReplaced()
    {
        Assert.ThrowsAsync<FileNotFoundException>((Func<Task>)(async () => await new RuneToolchain().PrepareAsync(new() { SlangCompilerPath = Path.Combine(_cache,"missing-tool") }, null, CancellationToken.None)));
        Assert.That(Directory.Exists(_cache), Is.False);
    }

    [Test]
    public async Task RuneCompletionRemainsAvailableWhileToolProgressWaitsForTheClient()
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var name = "rune-bootstrap-" + Guid.NewGuid().ToString("N");
        await using var serverStream = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var clientStream = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var connect = serverStream.WaitForConnectionAsync(lifetime.Token);
        await clientStream.ConnectAsync(lifetime.Token);
        await connect;
        var running = new RuneLanguageServer(new(serverStream, serverStream)).RunAsync(lifetime.Token);
        var client = new LspConnection(clientStream, clientStream);
        try
        {
            await client.SendAsync(new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { capabilities = new { window = new { workDoneProgress = true } }, initializationOptions = new { slangDiagnostics = false, slangLanguageServices = false } } });
            await client.ReadAsync(lifetime.Token);
            await client.SendAsync(new { jsonrpc = "2.0", method = "initialized", @params = new { } });
            var progress = (await client.ReadAsync(lifetime.Token))!.Value;
            Assert.That(progress.GetProperty("method").GetString(), Is.EqualTo("window/workDoneProgress/create"));
            var text = RuneLanguageTestSource.Basic;
            var uri = "untitled:bootstrap.rune";
            await client.SendAsync(new { jsonrpc = "2.0", method = "textDocument/didOpen", @params = new { textDocument = new { uri, languageId = "rune", version = 1, text } } });
            var position = new RuneSourceText(uri, text).Position(text.IndexOf("MissingIdentifier", StringComparison.Ordinal));
            await client.SendAsync(new { jsonrpc = "2.0", id = 2, method = "textDocument/completion", @params = new { textDocument = new { uri }, position } });
            using var responseDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            JsonElement response;
            do { response = (await client.ReadAsync(responseDeadline.Token))!.Value; }
            while (!response.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || id.GetInt32() != 2);
            Assert.That(response.GetProperty("result").EnumerateArray().Any(item => item.GetProperty("label").GetString() == "vk::binding"), Is.True);
            await client.SendAsync(new { jsonrpc = "2.0", id = progress.GetProperty("id"), result = new { } });
            do { response = (await client.ReadAsync(lifetime.Token))!.Value; }
            while (!response.TryGetProperty("method", out var method) || method.GetString() != "$/progress" || response.GetProperty("params").GetProperty("value").GetProperty("kind").GetString() != "end");
            await client.SendAsync(new { jsonrpc = "2.0", id = 3, method = "shutdown", @params = new { } });
            do { response = (await client.ReadAsync(lifetime.Token))!.Value; }
            while (!response.TryGetProperty("id", out var shutdownId) || shutdownId.ValueKind != JsonValueKind.Number || shutdownId.GetInt32() != 3);
            await client.SendAsync(new { jsonrpc = "2.0", method = "exit", @params = new { } });
            Assert.That(await running.WaitAsync(lifetime.Token), Is.Zero);
        }
        finally { lifetime.Cancel(); clientStream.Dispose(); try { await running.WaitAsync(TimeSpan.FromSeconds(10)); } catch (Exception error) when (error is OperationCanceledException or IOException) { } }
    }

    private static RuneToolAsset Asset(byte[] bytes) => new("test", "1", "test", "https://example.invalid/tool.zip", Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length, ["bin/tool"]);
    private static byte[] Archive(string name, string content)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        using (var writer = new StreamWriter(zip.CreateEntry(name).Open())) writer.Write(content);
        return stream.ToArray();
    }
}
