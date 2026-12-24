using System.Diagnostics;
using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Lexer;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using IgdrasilEngine.RuneTooling.LanguageServer;
using SynLex.LexicalAnalysis;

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
        var compiler = Environment.GetEnvironmentVariable("RUNE_TEST_REMOTE_SLANGC") ?? LspTestEnvironment.Compiler();
        var slangd = Environment.GetEnvironmentVariable("RUNE_TEST_REMOTE_SLANGD") ?? Environment.GetEnvironmentVariable("RUNE_TEST_SLANGD") ?? (compiler is null ? "" : Path.Combine(Path.GetDirectoryName(compiler)!, "slangd" + (OperatingSystem.IsWindows() ? ".exe" : "")));
        if (remote is null && !File.Exists(slangd)) Assert.Ignore("Set RUNE_TEST_SLANGD or IGDRASIL_TEST_SLANGC to exercise the real Slang language service.");
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "Rune", "Rune.LanguageServer"))) root = root.Parent;
        Assert.That(root, Is.Not.Null);
        _root = root!.FullName;
        var command = remote is null ? new[] { "dotnet", Path.Combine(root!.FullName, "Rune", "Rune.LanguageServer", "bin", LspTestEnvironment.Configuration, "net8.0", "Rune.LanguageServer.dll") } : JsonSerializer.Deserialize<string[]>(remote)!;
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
        Assert.That(RuneParser.Parse(new RuneSourceText(Uri, formatted)).Diagnostics, Is.Empty);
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
        var before = RuneLexer.Tokenize(new RuneSourceText(Uri, source));
        var after = RuneLexer.Tokenize(new RuneSourceText(Uri, formatted));
        Assert.That(after.Diagnostics, Is.Empty);
        Assert.That(Tokens(after), Is.EqualTo(Tokens(before)), "Formatting must preserve shader expressions, literals and declaration order.");
        static IEnumerable<string> Tokens(LexerResult syntax)
        {
            // Compare each body separately; preserve literals and compound operators.
            foreach (var body in syntax.Tokens!.Where(item => (RuneLexer.Kind)item.Type == RuneLexer.Kind.EmbeddedSource))
            {
                yield return "<body>";
                var text = body.Content[3..body.Content.LastIndexOf("\"\"\"", StringComparison.Ordinal)];
                var pattern = """//[^\r\n]*|/\*[\s\S]*?\*/|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|[A-Za-z_][A-Za-z_0-9]*|(?:0[xX][0-9a-fA-F]+|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)[uUlLfFhH]*|<<=|>>=|\+\+|--|->|::|&&|\|\||==|!=|<=|>=|<<|>>|[+*/%&|^\-]=|[^\s]""";
                foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text, pattern))
                    if (!match.Value.StartsWith("//") && !match.Value.StartsWith("/*")) yield return match.Value;
            }
        }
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
            if (diagnostics.EnumerateArray().All(item => item.GetProperty("code").GetString() != "SLANG3001")) continue;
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

    [Test]
    public async Task FullIntelliSenseUsesRealStructLightsTexturesLocalsIntrinsicsAndOverloads()
    {
        var text=Text.Replace("Float Gain = 1","Float Gain = 1\nTexture2D Albedo = \"\"")
            .Replace("struct Inputs { float unusedField; };","struct SurfaceData { float3 normal; float roughness; };\n/// Evaluate a surface response.\nfloat evaluate(SurfaceData surface, float amount){return surface.roughness*amount;}\nint evaluate(int amount){return amount;}")
            .Replace("float local = helper(uv.x);","SurfaceData surface; surface.normal = float3(0,0,1); surface.roughness = 0.5;\nRuneLightData light = RuneLights[0];\nfloat localValue = evaluate(surface, uv.x);\nfloat textureValue = Albedo.Sample(uv).x;\nfloat local = sin(localValue) + surface.normal.x + light.color.x;");
        await Notify("textDocument/didChange",new {textDocument=new {uri=Uri,version=2},contentChanges=new[]{new {text}}});
        async Task<JsonElement> CompletionAfter(string marker)
        {
            var position=new RuneSourceText(Uri,text).Position(text.IndexOf(marker,StringComparison.Ordinal)+marker.Length);
            return await Request("textDocument/completion",new {textDocument=new {uri=Uri},position});
        }
        async Task Expect(string marker,string name)
        {
            var items=await CompletionAfter(marker);
            Assert.That(items.EnumerateArray().Any(item=>item.GetProperty("label").GetString()!.StartsWith(name,StringComparison.Ordinal) && item.TryGetProperty("data",out _)),Is.True,marker+": "+items);
        }
        await Expect("surface.","normal");
        await Expect("light.","color");
        await Expect("Albedo.","Sample");
        await Expect("float local = ","localValue");
        await Expect("float local = ","sin");
        await Expect("float local = ","RuneLights");
        await Expect("float local = ","RuneProjection");
        await Expect("float local = ","SurfaceData");
        var signature=await Request("textDocument/signatureHelp",new {textDocument=new {uri=Uri},position=new RuneSourceText(Uri,text).Position(text.IndexOf("evaluate(surface,",StringComparison.Ordinal)+"evaluate(".Length)});
        Assert.That(signature.GetProperty("signatures").GetArrayLength(),Is.GreaterThanOrEqualTo(2),signature.ToString());
        Assert.That(signature.ToString(),Does.Contain("amount"));
        var hover=await Request("textDocument/hover",new {textDocument=new {uri=Uri},position=new RuneSourceText(Uri,text).Position(text.IndexOf("surface.normal",StringComparison.Ordinal)+2)});
        Assert.That(hover.ToString(),Does.Contain("SurfaceData"));
        var documentation=await Request("textDocument/hover",new {textDocument=new {uri=Uri},position=new RuneSourceText(Uri,text).Position(text.IndexOf("evaluate(surface,",StringComparison.Ordinal)+2)});
        Assert.That(documentation.ToString(),Does.Contain("Evaluate a surface response"));
    }

    [Test]
    public async Task SemanticTokensMapOnlyAuthoredStageRangesIncludingUtf16()
    {
        var tokens=await Request("textDocument/semanticTokens/full",new {textDocument=new {uri=Uri}});
        var data=tokens.GetProperty("data").EnumerateArray().Select(item=>item.GetInt32()).ToArray();
        Assert.That(data.Length,Is.GreaterThan(0));
        var line=0; var column=0; var source=new RuneSourceText(Uri,Text);
        var syntax= RuneLexer.Tokenize(source);
        var names=new List<string>();
        var runeNames=new List<string>();
        Assert.That(data.Length % 5, Is.Zero);
        for(var index=0;index<data.Length;index+=5)
        {
            line+=data[index]; column=data[index]==0?column+data[index+1]:data[index+1];
            var start=source.Offset(new(line,column));
            Assert.That(line, Is.InRange(0, source.LineCount-1));
            Assert.That(column, Is.GreaterThanOrEqualTo(0));
            Assert.That(data[index+2], Is.GreaterThan(0));
            Assert.That(column+data[index+2], Is.LessThanOrEqualTo(source.Line(line).Length));
            var owner=syntax.Tokens!.FirstOrDefault(item=>start>=item.Offset && start+data[index+2]<=item.EndOffset);
            Assert.That(owner.Length, Is.GreaterThan(0), "Token must belong to authored source");
            var name=Text.Substring(start,data[index+2]);
            if ((RuneLexer.Kind)owner.Type==RuneLexer.Kind.EmbeddedSource) names.Add(name);
            else runeNames.Add(name);
        }
        Assert.That(runeNames, Is.Not.Empty);
        Assert.That(names,Does.Contain("helper"));
        Assert.That(names,Does.Contain("local"));
        Assert.That(names,Does.Not.Contain("_RunePropertyData"));
    }

    [TestCase("UnknownLiveValue")]
    [TestCase("Inputs(1)")]
    [TestCase(";")]
    public async Task OfficialSlangDiagnosticsReportUnsavedErrorsWithoutSlangc(string expression)
    {
        var text=Text.Replace("float unused = 3;","float unused = "+expression+";");
        await Notify("textDocument/didChange",new {textDocument=new {uri=Uri,version=2},contentChanges=new[]{new {text}}});
        while(true)
        {
            var message=(await _client.ReadAsync(_timeout.Token))!.Value;
            if(!message.TryGetProperty("method",out var method) || method.GetString()!="textDocument/publishDiagnostics") continue;
            var parameters=message.GetProperty("params");
            if(!parameters.TryGetProperty("version",out var version) || version.GetInt32()!=2) continue;
            var error=parameters.GetProperty("diagnostics").EnumerateArray().FirstOrDefault(item=>item.GetProperty("code").GetString()!.StartsWith("SLANGD",StringComparison.Ordinal) && item.GetProperty("severity").GetInt32()==1);
            if(error.ValueKind==JsonValueKind.Undefined) continue;
            Assert.That(ReadRange(error.GetProperty("range")).Start.Line,Is.EqualTo(new RuneSourceText(Uri,text).Position(text.IndexOf("float unused =",StringComparison.Ordinal)).Line));
            break;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task IncompleteMemberExpressionsStillUseCompilerCompletion(bool endOfFile)
    {
        var text=Text.Replace("float unused = 3;","Inputs surface;\nsurface.");
        if(endOfFile) text=text[..(text.IndexOf("surface.",StringComparison.Ordinal)+"surface.".Length)];
        await Notify("textDocument/didChange",new {textDocument=new {uri=Uri,version=2},contentChanges=new[]{new {text}}});
        var position=new RuneSourceText(Uri,text).Position(text.IndexOf("surface.",StringComparison.Ordinal)+"surface.".Length);
        var completion=await Request("textDocument/completion",new {textDocument=new {uri=Uri},position});
        Assert.That(completion.EnumerateArray().Any(item=>item.GetProperty("label").GetString()=="unusedField" && item.TryGetProperty("data",out _)),Is.True,"Missing expected official completion.");
        Assert.That(completion.EnumerateArray().Any(item=>item.GetProperty("label").GetString()=="Shader"),Is.False);
    }

    [Test]
    public async Task ImportedModulesProvideCompilerCompletionAndExternalDefinitions()
    {
        if(Environment.GetEnvironmentVariable("RUNE_TEST_REMOTE_SLANGC") is not null) Assert.Ignore("Module fixture requires a shared filesystem with the server.");
        var directory=Path.Combine(Path.GetTempPath(),"rune-import-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var uri=new System.Uri(Path.Combine(directory,"import.rune")).AbsoluteUri;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory,"RuneImportedTest.slang"),"public float ImportedResponse(float value){return value*2;}");
            var text=Text.Replace("struct Inputs { float unusedField; };","import RuneImportedTest;\nstruct Inputs { float unusedField; };").Replace("helper(uv.x)","ImportedResponse(uv.x)");
            await Notify("textDocument/didOpen",new {textDocument=new {uri,languageId="rune",version=1,text}});
            var position=new RuneSourceText(uri,text).Position(text.IndexOf("ImportedResponse(uv.x)",StringComparison.Ordinal));
            var completion=await Request("textDocument/completion",new {textDocument=new {uri},position});
            Assert.That(completion.EnumerateArray().Any(item=>item.GetProperty("label").GetString()!.StartsWith("ImportedResponse",StringComparison.Ordinal) && item.TryGetProperty("data",out _)),Is.True,"Missing expected official completion.");
            var definition=await Request("textDocument/definition",new {textDocument=new {uri},position});
            Assert.That(definition.GetArrayLength(),Is.EqualTo(1));
            Assert.That(definition[0].GetProperty("uri").GetString()!.EndsWith("RuneImportedTest.slang",StringComparison.OrdinalIgnoreCase),Is.True);
            var rename=await RawRequest("textDocument/rename",new {textDocument=new {uri},position,newName="ChangedImport"});
            Assert.That(!rename.TryGetProperty("result",out var changes) || changes.ValueKind==JsonValueKind.Null,Is.True,"External declarations must not be rewritten from embedded Rune.");
        }
        finally
        {
            await Notify("textDocument/didClose",new {textDocument=new {uri}});
            Directory.Delete(directory,true);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task RuneModuleCompletionResolvesCustomFieldsMethodsAndInheritedImports(bool standalone)
    {
        if (Environment.GetEnvironmentVariable("RUNE_TEST_REMOTE_SLANGC") is not null)
            Assert.Ignore("The authoring fixture requires a shared filesystem.");
        var directory = Directory.CreateTempSubdirectory("rune-modular-editor-");
        var document = Path.Combine(directory.FullName, standalone ? "sample.runemodule" : "effect.rune");
        var uri = new System.Uri(document).AbsoluteUri;
        if (OperatingSystem.IsWindows())
            uri = System.Text.RegularExpressions.Regex.Replace(uri, @"^file:///([a-zA-Z]):", "file:///$1%3A");

        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "field.runemodule"), """"
                Module "Volume/Fields"
                {
                    InstanceProperties
                    {
                        Float InstanceGain = 1.0
                    }
                    Source = """
                        struct DensityField
                        {
                            float CustomDensity;
                            float EvaluateCustom(float sample) { return sample * CustomDensity; }
                        };
                    """
                }
                """");
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "base.runebase"), """
                Abstract Shader "Tests/Base"
                {
                    Import "field.runemodule"
                }
                """);
            var code = """
                float Sample(Volume::Fields::DensityField field)
                {
                    let instance = Volume::Fields::GetInstanceProperties(4);
                    return field.CustomDensity + field.EvaluateCustom(0.5) + instance.InstanceGain;
                }
                """;
            var text = standalone ? $$""""
                Module "Volume/Sample"
                {
                    Import "field.runemodule"
                    Source = """
                        {{code}}
                    """
                }
                """" : $$""""
                Shader "Tests/Child"
                Extends "base.runebase"
                {
                    Pass "Effect"
                    {
                        Draw Fullscreen
                        Fragment = """
                            {{code}}
                            float4 main() : SV_Target { return 1; }
                        """
                    }
                }
                """";
            // There is no on-disk active document: the projection must use the editable snapshot.
            await Notify("textDocument/didOpen", new { textDocument = new { uri, languageId = "rune", version = 1, text } });
            var source = new RuneSourceText(uri, text);
            var position = source.Position(text.IndexOf("field.CustomDensity", StringComparison.Ordinal) + "field.".Length);
            var completion = await Request("textDocument/completion", new { textDocument = new { uri }, position });
            var labels = completion.EnumerateArray().Where(item => item.TryGetProperty("data", out _))
                .Select(item => item.GetProperty("label").GetString()).ToArray();
            Assert.That(labels, Has.Some.StartWith("CustomDensity"));
            Assert.That(labels, Has.Some.StartWith("EvaluateCustom"));

            position = source.Position(text.IndexOf("instance.InstanceGain", StringComparison.Ordinal) + "instance.".Length);
            var instanceCompletion = await Request("textDocument/completion", new { textDocument = new { uri }, position });
            Assert.That(instanceCompletion.EnumerateArray().Any(item =>
                item.GetProperty("label").GetString()!.StartsWith("InstanceGain", StringComparison.Ordinal)), Is.True);

            position = source.Position(text.IndexOf("field.EvaluateCustom", StringComparison.Ordinal) + "field.Evaluate".Length);
            var hover = await Request("textDocument/hover", new { textDocument = new { uri }, position });
            Assert.That(hover.GetRawText(), Does.Contain("EvaluateCustom").And.Contain("float"));
            position = source.Position(text.IndexOf("EvaluateCustom(0.5", StringComparison.Ordinal) + "EvaluateCustom(".Length);
            var signature = await Request("textDocument/signatureHelp", new { textDocument = new { uri }, position });
            Assert.That(signature.GetRawText(), Does.Contain("EvaluateCustom").And.Contain("sample"));
        }
        finally
        {
            await Notify("textDocument/didClose", new { textDocument = new { uri } });
            directory.Delete(recursive: true);
        }
    }

    [Test]
    public async Task ComputeBuiltinsAreScopedToTheirVirtualStage()
    {
        var text=File.ReadAllText(Path.Combine(_root,"Rune","Tests","Assets","compute.rune"));
        await Notify("textDocument/didChange",new {textDocument=new {uri=Uri,version=2},contentChanges=new[]{new {text}}});
        var source=new RuneSourceText(Uri,text);
        var compute=await Request("textDocument/completion",new {textDocument=new {uri=Uri},position=source.Position(text.IndexOf("RuneOutputSize()",StringComparison.Ordinal))});
        Assert.That(compute.EnumerateArray().Any(item=>item.GetProperty("label").GetString()!.StartsWith("RuneStore",StringComparison.Ordinal) && item.TryGetProperty("data",out _)),Is.True);
        Assert.That(compute.EnumerateArray().Any(item=>item.GetProperty("label").GetString()=="RuneOutput" && item.TryGetProperty("data",out _)),Is.True);
        var fragment=await Request("textDocument/completion",new {textDocument=new {uri=Uri},position=source.Position(text.IndexOf("return RuneSampleColor(uv)",StringComparison.Ordinal)+"return ".Length)});
        Assert.That(fragment.EnumerateArray().Any(item=>item.GetProperty("label").GetString()=="RuneOutput"),Is.False);
    }

    [Test]
    public async Task StaleCompletionResolveCannotApplyOldEdits()
    {
        var items=await Request("textDocument/completion",new {textDocument=new {uri=Uri},position=Position("helper(uv.x)")});
        var item=items.EnumerateArray().First(entry=>entry.TryGetProperty("data",out _));
        await Notify("textDocument/didChange",new {textDocument=new {uri=Uri,version=2},contentChanges=new[]{new {text=Text+"\n// changed"}}});
        var result=await RawRequest("completionItem/resolve",item);
        Assert.That(result.GetProperty("error").GetProperty("message").GetString(),Does.Contain("older Rune document version"));
    }

    [Test]
    public async Task UnchangedNativeErrorsSurviveUnrelatedEditsAndClearWhenFixed()
    {
        var invalid=Text.Replace("float unused = 3;","float unused = PersistentError;");
        foreach(var (version,text,errorExpected) in new[]{(2,invalid,true),(3,invalid.Replace("// local helper:","// unrelated comment:"),true),(4,Text,false)})
        {
            await Notify("textDocument/didChange",new {textDocument=new {uri=Uri,version},contentChanges=new[]{new {text}}});
            var emptyPublications=0;
            while(true)
            {
                var message=(await _client.ReadAsync(_timeout.Token))!.Value;
                if(!message.TryGetProperty("method",out var method)||method.GetString()!="textDocument/publishDiagnostics") continue;
                var data=message.GetProperty("params");
                if(!data.TryGetProperty("version",out var actual)||actual.GetInt32()!=version) continue;
                var diagnostics=data.GetProperty("diagnostics").EnumerateArray().ToArray();
                var found=diagnostics.Any(item=>item.GetProperty("code").GetString()!.StartsWith("SLANGD",StringComparison.Ordinal) && item.GetProperty("message").GetString()!.Contains("PersistentError",StringComparison.Ordinal));
                Assert.That(diagnostics.Any(item=>item.GetProperty("code").GetString()=="RUNE3000"),Is.False,"Native service must remain available.");
                if(errorExpected && !found) continue;
                if(!errorExpected && diagnostics.Length==0 && ++emptyPublications<2) continue; // Fast and native publications.
                Assert.That(found,Is.EqualTo(errorExpected));
                break;
            }
        }
    }
    [Test]
    public async Task ProjectionMappingRefreshesWhenOnlyRuneEnvelopeLinesChange()
    {
        await Request("textDocument/definition",new {textDocument=new {uri=Uri},position=Position("local + helper")});
        var text=Text.Replace("Shader \"Embedded\"","Shader \"Embedde\"\n");
        Assert.That(text.IndexOf("local = helper",StringComparison.Ordinal),Is.EqualTo(Text.IndexOf("local = helper",StringComparison.Ordinal)));
        var source=new RuneSourceText(Uri,text);
        await Notify("textDocument/didChange",new {textDocument=new {uri=Uri,version=2},contentChanges=new[]{new {text}}});
        var definition=await Request("textDocument/definition",new {textDocument=new {uri=Uri},position=source.Position(text.IndexOf("local + helper",StringComparison.Ordinal))});
        Assert.That(ReadRange(definition[0].GetProperty("range")).Start,Is.EqualTo(source.Position(text.IndexOf("local = helper",StringComparison.Ordinal))));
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
