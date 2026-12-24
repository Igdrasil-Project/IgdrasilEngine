using System.Diagnostics;
using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.LanguageServer;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ScrollLanguageServerTests
{
    [TestCase("repository")]
    [TestCase("project")]
    [TestCase("single-file")]
    public void ScrollDemoResolvesTheSameAssetKeysFromRepositoryAndProjectRoots(string mode)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "RenderWorkbench/ScrollDemo/Assets"))) root = root.Parent;
        Assert.That(root, Is.Not.Null);
        var demo = Path.Combine(root!.FullName, "RenderWorkbench/ScrollDemo");
        RuneSourceText Open(string relativePath)
        {
            var path = Path.Combine(demo, "Assets", relativePath);
            var uri = new Uri(path).AbsoluteUri;
            if (OperatingSystem.IsWindows())
                uri = uri[..9] + "%3A" + uri[10..];
            return new(uri, File.ReadAllText(path));
        }
        var packed = Open("Materials/PackedMaterial.scroll");
        var inherited = Open("Materials/RoughCopper.scroll");
        var workspace = new ScrollWorkspace();
        workspace.SetRoots(mode switch { "repository" => [root.FullName], "project" => [demo], _ => [] });
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.Hover(packed, new(1, 8), [packed]), Does.Contain("parent: \"Materials/PackedMaterial\""));
            Assert.That(workspace.Analyze(packed, [packed]), Is.Empty);
            Assert.That(workspace.Analyze(inherited, [inherited]), Is.Empty);
        }
    }

    private const string Shader = "Shader \"Program\"\n{\nProperties\n{\n[Enum(\"Low\" = 16, \"High\" = 128)] Int Mode = 16\n[Range(0, 1)] Float Gain = 0.5\nBool Enabled = true\nTexture2D Albedo = \"white\"\n}\nPass \"Main\"\n{\nDraw Fullscreen\nDepthTest Off\nDepthWrite Off\nFragment = \"\"\"\nfloat4 main():SV_Target{return float4(1,1,1,1);}\n\"\"\"\n}\n}\n";

    [Test]
    public async Task RealServerRoutesScrollAndRevalidatesUnsavedRuneAndParentChanges()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "Rune/Rune.LanguageServer"))) root = root.Parent;
        Assert.That(root, Is.Not.Null);
        var workspace = Path.Combine(TestContext.CurrentContext.WorkDirectory, "scroll-lsp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(workspace, "Assets/Shaders"));
        Directory.CreateDirectory(Path.Combine(workspace, "Assets/Textures"));
        File.WriteAllText(Path.Combine(workspace, "Assets/Shaders/Test.rune"), Shader);
        File.WriteAllBytes(Path.Combine(workspace, "Assets/Textures/Color.png"), []); // Only discovery; semantic texture metadata never decodes pixels.
        var parentPath = Path.Combine(workspace, "Assets/Parent.scroll");
        File.WriteAllText(parentPath, "version: 1\nname: Parent\ntype: Pipeline\nshader: Shaders/Test\nparameters: {Mode: Low}");
        var uri = new Uri(Path.Combine(workspace, "Assets/Materials/ChildPreset.scroll")).AbsoluteUri;
        var parentUri = new Uri(parentPath).AbsoluteUri;
        var shaderUri = new Uri(Path.Combine(workspace, "Assets/Shaders/Test.rune")).AbsoluteUri;
        var text = "version: 1\nname: Child\nparent: Parent\nparameters:\n  Gain: 0.5\n  Mode: High\n  Albedo: white\n";
        var command = Environment.GetEnvironmentVariable("RUNE_TEST_SERVER_COMMAND") is { } remote ? JsonSerializer.Deserialize<string[]>(remote)! : new[] {"dotnet", Path.Combine(root!.FullName, "Rune", "Rune.LanguageServer", "bin", LspTestEnvironment.Configuration, "net8.0", "Rune.LanguageServer.dll")};
        var start = new ProcessStartInfo(command[0]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in command.Skip(1)) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var client = new LspConnection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream);
        try
        {
            await Send("initialize", new {rootUri = new Uri(workspace).AbsoluteUri, initializationOptions = new {autoDownloadTools = false, slangDiagnostics = false, slangLanguageServices = false, diagnosticDebounce = 10}}, 1);
            await Response(1);
            await Send("initialized", new { });
            await Open(uri, "scroll", text);
            await Send("textDocument/hover", new {textDocument = new {uri}, position = new {line = 1, character = 8}}, 7);
            var assetHover = (await Response(7)).GetProperty("contents").GetProperty("value").GetString();
            Assert.That(assetHover, Does.Contain("parent: \"Materials/ChildPreset\""));
            Assert.That((await Diagnostics(uri)).GetArrayLength(), Is.Zero);
            await Send("textDocument/completion", new {textDocument = new {uri}, position = new {line = 5, character = 8}}, 2);
            var choices = (await Response(2)).EnumerateArray().ToArray();
            Assert.That(choices.Select(c => c.GetProperty("label").GetString()), Does.Contain("High"));
            Assert.That(choices.First(c => c.GetProperty("label").GetString() == "High").GetProperty("detail").GetString(), Does.Contain("128"));
            await Send("textDocument/completion", new {textDocument = new {uri}, position = new {line = 6, character = 10}}, 3);
            Assert.That((await Response(3)).EnumerateArray().Select(c => c.GetProperty("label").GetString()), Does.Contain("Textures/Color").And.Contain("normal"));
            await Send("textDocument/definition", new {textDocument = new {uri}, position = new {line = 5, character = 3}}, 4);
            Assert.That((await Response(4))[0].GetProperty("uri").GetString(), Is.EqualTo(shaderUri));
            await Send("textDocument/hover", new {textDocument = new {uri}, position = new {line = 5, character = 4}}, 5);
            Assert.That((await Response(5)).GetProperty("contents").GetProperty("value").GetString(), Does.Contain("128").And.Contain("High"));
            // Unsaved Rune contract invalidates a dependent Scroll without changing its own version.
            await Open(shaderUri, "rune", Shader.Replace("\"High\" = 128", "\"Ultra\" = 256"));
            var invalid = await Diagnostics(uri, "SCROLL2008");
            Assert.That(invalid.EnumerateArray().Any(d => d.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32() == 5), Is.True);
            await Change(shaderUri, 2, Shader);
            Assert.That((await Diagnostics(uri)).GetArrayLength(), Is.Zero);
            await Send("textDocument/hover", new {textDocument = new {uri = shaderUri}, position = new {line = 0, character = 9}}, 6);
            var shaderHover = (await Response(6)).GetProperty("contents").GetProperty("value").GetString();
            Assert.That(shaderHover, Does.Contain("shader: \"Shaders/Test\""));
            // Unsaved parent edits are also used, not stale disk contents.
            await Open(parentUri, "scroll", "version: 1\nname: Parent\ntype: Pipeline\nshader: Missing");
            await Diagnostics(uri, "SCROLL2005");
            await Change(parentUri, 2, File.ReadAllText(parentPath));
            Assert.That((await Diagnostics(uri)).GetArrayLength(), Is.Zero);
            await Change(uri, 2, text.Replace("Gain: 0.5", "Gain: 2"));
            var error = await Diagnostics(uri, "SCROLL2008");
            Assert.That(error[0].GetProperty("range").GetProperty("start").GetProperty("line").GetInt32(), Is.EqualTo(4));
            await Send("shutdown", new { }, 99); await Response(99);
            await Send("exit", new { }); await process.WaitForExitAsync(timeout.Token);
            Assert.That(process.ExitCode, Is.Zero, await stderr);
        }
        finally { if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); } Directory.Delete(workspace, true); }

        Task Open(string document, string languageId, string source) => Send("textDocument/didOpen", new {textDocument = new {uri = document, languageId, version = 1, text = source}});
        Task Change(string document, int version, string source) => Send("textDocument/didChange", new {textDocument = new {uri = document, version}, contentChanges = new[] {new {text = source}}});
        Task Send(string method, object parameters, int? id = null) => id is null ? client.SendAsync(new {jsonrpc = "2.0", method, @params = parameters}) : client.SendAsync(new {jsonrpc = "2.0", id, method, @params = parameters});
        async Task<JsonElement> Response(int id)
        {
            while (true)
            {
                var message = (await client.ReadAsync(timeout.Token))!.Value;
                if (!message.TryGetProperty("id", out var actual) || actual.GetInt32() != id) continue;
                Assert.That(message.TryGetProperty("error", out var error), Is.False, error.ToString()); return message.GetProperty("result");
            }
        }
        async Task<JsonElement> Diagnostics(string document, string? code = null)
        {
            while (true)
            {
                var message = (await client.ReadAsync(timeout.Token))!.Value;
                if (!message.TryGetProperty("method", out var method) || method.GetString() != "textDocument/publishDiagnostics") continue;
                var parameters = message.GetProperty("params"); if (parameters.GetProperty("uri").GetString() != document) continue;
                var diagnostics = parameters.GetProperty("diagnostics");
                if (code is null ? diagnostics.GetArrayLength() == 0 : diagnostics.EnumerateArray().Any(d => d.GetProperty("code").GetString() == code)) return diagnostics;
            }
        }
    }

    [Test]
    public void WorkspaceCompletionUsesActualContractsAndRecoversIncompletePropertyLines()
    {
        var workspace = new ScrollWorkspace();
        var shader = new RuneSourceText("untitled:Test.rune", Shader);
        var source = new RuneSourceText("untitled:Config.scroll", "version: 1\nname: Test\ntype: Pipeline\nshader: untitled:Test\nparameters:\n  Ga");
        var choices = workspace.Complete(source, new RunePosition(5, 4), [shader, source]);
        Assert.That(choices.Select(c => c.Label), Does.Contain("Gain").And.Contain("Mode"));
        Assert.That(choices.First(c => c.Label == "Gain").Detail, Does.Contain("Range").And.Contain("0.5"));
        Assert.That(workspace.Complete(new(source.Document, "sh"), new(0, 2), [shader]).Select(c => c.Label), Does.Contain("shader").And.Contain("parent"));
    }

    [Test]
    public void UnsavedDocumentsWithConflictingCanonicalIdsAreDiagnosed()
    {
        var workspace = new ScrollWorkspace();
        var rune = new RuneSourceText("untitled:Same.rune", Shader);
        var scroll = new RuneSourceText("untitled:Same.scroll", "version: 1\nname: Same\ntype: Pipeline\nshader: untitled:Same");
        Assert.That(workspace.Analyze(scroll, [rune, scroll]).Single().Code, Is.EqualTo("SCROLL2010"));
    }

    [TestCase("json")]
    [TestCase("yaml")]
    [TestCase("yml")]
    public void ManifestAssetRootDrivesShaderParentTextureAndBooleanSuggestions(string format)
    {
        var directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "scroll-workspace-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "Content/Shaders"));
        Directory.CreateDirectory(Path.Combine(directory, "Content/Textures"));
        try
        {
            File.WriteAllText(Path.Combine(directory, "igdrasil.build." + format), format == "json" ? "{\"assetDirectory\":\"Content\"}" : "assetDirectory: Content");
            File.WriteAllText(Path.Combine(directory, "Content/Shaders/Test.rune"), Shader);
            File.WriteAllBytes(Path.Combine(directory, "Content/Textures/Color.png"), []);
            File.WriteAllText(Path.Combine(directory, "Content/Parent.scroll"), "version: 1\nname: Parent\ntype: Pipeline\nshader: Shaders/Test");
            var workspace = new ScrollWorkspace(); workspace.SetRoots([directory]);
            var source = new RuneSourceText(new Uri(Path.Combine(directory, "Content/Config.scroll")).AbsoluteUri, "version: 1\nname: Config\ntype: Pipeline\nshader: Shaders/Test\nparameters:\n  Enabled: true\n  Albedo: white");
            Assert.That(workspace.Complete(source, new(3, 10), [source]).Select(c => c.Label), Is.EqualTo(new[] {"Shaders/Test"}));
            Assert.That(workspace.Complete(source, new(5, 14), [source]).Select(c => c.Label), Is.EquivalentTo(new[] {"true", "false"}));
            Assert.That(workspace.Complete(source, new(6, 12), [source]).Select(c => c.Label), Does.Contain("Textures/Color").And.Not.Contain("Shaders/Test"));
            Assert.That(workspace.Complete(new(source.Document, "parent: "), new(0, 8), [source]).Select(c => c.Label), Is.EqualTo(new[] {"Parent"}));
        }
        finally { Directory.Delete(directory, true); }
    }
}



