using System.Diagnostics;
using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.LanguageServer;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneLanguageServerTests
{
    [Test]
    public async Task RealStdioServerSupportsUnsavedEditsMappedErrorsFeaturesAndOrderedShutdown()
    {
        var root=new DirectoryInfo(AppContext.BaseDirectory);
        while(root is not null && !File.Exists(Path.Combine(root.FullName,"Rune","Rune.LanguageServer","Rune.LanguageServer.csproj"))) root=root.Parent;
        Assert.That(root,Is.Not.Null);
        var server=Path.Combine(root!.FullName,"Rune","Rune.LanguageServer","bin",LspTestEnvironment.Configuration,"net8.0","Rune.LanguageServer.dll");
        var remote=Environment.GetEnvironmentVariable("RUNE_TEST_SERVER_COMMAND");
        var command=remote is null?new[]{"dotnet",server}:JsonSerializer.Deserialize<string[]>(remote)!;
        var start=new ProcessStartInfo(command[0]) {RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
        var compilerPidFile=Path.Combine(Path.GetTempPath(),"rune-lsp-compiler-"+Guid.NewGuid().ToString("N")+".json");
        start.Environment["RUNE_COMPILER_PID_FILE"]=compilerPidFile;
        foreach(var argument in command.Skip(1))start.ArgumentList.Add(argument);
        using var process=Process.Start(start)!; var errors=process.StandardError.ReadToEndAsync();
        try
        {
            var client=new LspConnection(process.StandardOutput.BaseStream,process.StandardInput.BaseStream);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var uri=new Uri(Path.Combine(Path.GetTempPath(), "rune-protocol-"+Guid.NewGuid().ToString("N")+".rune")).AbsoluteUri;
            var valid=RuneLanguageTestSource.Basic.Replace("MissingIdentifier","mul(RuneProjection,float4(uv,0,1))").Replace("DepthTest Off","DepthCompare Less\n        DepthTest Off");
            var remoteTool=Environment.GetEnvironmentVariable("RUNE_TEST_REMOTE_SLANGC");
            var tool=remoteTool ?? LspTestEnvironment.Compiler();
            var hasCompiler=remoteTool is not null || File.Exists(tool);
            await Send("initialize",new {initializationOptions=new {autoDownloadTools=false,slangCompilerPath=tool ?? "slangc",slangDiagnostics=hasCompiler,slangLanguageServices=false,diagnosticDebounce=20,compilationTimeout=10000}},1);
            var initialization=await Response(1); Assert.That(initialization.GetProperty("result").GetProperty("capabilities").GetProperty("positionEncoding").GetString(),Is.EqualTo("utf-16"));
            await Send("initialized",new { });
            await Send("textDocument/didOpen",new {textDocument=new {uri,languageId="rune",version=1,text=valid}});
            var opened=await Diagnostics(1,false); Assert.That(opened.GetProperty("params").GetProperty("diagnostics").GetArrayLength(),Is.Zero);
            var source=new RuneSourceText(uri,valid); var expression="mul(RuneProjection,float4(uv,0,1))";
            var offset=valid.IndexOf(expression,StringComparison.Ordinal);
            var range=new RuneRange(source.Position(offset),source.Position(offset+expression.Length));
            await Send("textDocument/didChange",new {textDocument=new {uri,version=2},contentChanges=new[]{new {range,text="MissingIdentifier"}}});
            if(hasCompiler)
            {
                var invalid=await Diagnostics(2,true);
                var diagnostic=invalid.GetProperty("params").GetProperty("diagnostics").EnumerateArray().First(item=>item.GetProperty("severity").GetInt32()==1);
                Assert.That(diagnostic.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32(),Is.EqualTo(range.Start.Character));
            }
            await Send("textDocument/didChange",new {textDocument=new {uri,version=3},contentChanges=new[]{new {text=valid}}});
            await Diagnostics(3,false);
            await Send("textDocument/didChange",new {textDocument=new {uri,version=4},contentChanges=new[]{new {text="Shader \"Incomplete\""}}});
            var syntaxError=await Diagnostics(4,true);
            Assert.That(syntaxError.GetProperty("params").GetProperty("diagnostics")[0].GetProperty("code").GetString(),Does.StartWith("RUNE"));
            for(var version=5;version<=20;version++)
                await Send("textDocument/didChange",new {textDocument=new {uri,version},contentChanges=new[]{new {text="Shader \"Incomplete\""}}});
            await Send("textDocument/didChange",new {textDocument=new {uri,version=21},contentChanges=new[]{new {text=valid}}});
            await Diagnostics(21,false);
            await Send("textDocument/didChange",new {textDocument=new {uri,version=10},contentChanges=new[]{new {text="out of order"}}});
            var comparison=source.Position(valid.IndexOf("DepthCompare",StringComparison.Ordinal)+"DepthCompare ".Length);
            await Send("textDocument/completion",new {textDocument=new {uri},position=comparison},2);
            var completions=await Response(2);
            Assert.That(completions.GetProperty("result").EnumerateArray().Any(item=>item.GetProperty("label").GetString()=="Less"),Is.True);
            var matrix=source.Position(valid.IndexOf("RuneProjection",StringComparison.Ordinal)+2);
            await Send("textDocument/hover",new {textDocument=new {uri},position=matrix},3);
            var hover=await Response(3); Assert.That(hover.GetProperty("result").GetProperty("contents").GetProperty("value").GetString(),Does.Contain("float4x4"));
            await Send("textDocument/documentSymbol",new {textDocument=new {uri}},4);
            var symbols=await Response(4); Assert.That(symbols.GetProperty("result")[0].GetProperty("name").GetString(),Is.EqualTo("Tooling"));
            var other="untitled:other.rune";
            await Send("textDocument/didOpen",new {textDocument=new {uri=other,languageId="rune",version=101,text="Shader \"OtherIncomplete\""}});
            await Diagnostics(101,true,other);
            await Send("textDocument/documentSymbol",new {textDocument=new {uri}},5);
            var original=await Response(5);Assert.That(original.GetProperty("result")[0].GetProperty("name").GetString(),Is.EqualTo("Tooling"));
            await Send("textDocument/didClose",new {textDocument=new {uri=other}});
            await Cleared(other);
            var gain=source.Position(valid.IndexOf("Gain",StringComparison.Ordinal)+1);
            await Send("textDocument/definition",new {textDocument=new {uri},position=gain},7);
            Assert.That((await Response(7)).GetProperty("result")[0].GetProperty("uri").GetString(),Is.EqualTo(uri));
            await Send("textDocument/references",new {textDocument=new {uri},position=gain,context=new {includeDeclaration=true}},8);
            Assert.That((await Response(8)).GetProperty("result").GetArrayLength(),Is.EqualTo(1));
            await Send("textDocument/prepareRename",new {textDocument=new {uri},position=gain},9);
            Assert.That((await Response(9)).GetProperty("result").ValueKind,Is.EqualTo(JsonValueKind.Null));
            await Send("textDocument/rename",new {textDocument=new {uri},position=gain,newName="Exposure"},10);
            var rename=(await Response(10, true)).GetProperty("error");
            Assert.That(rename.GetProperty("code").GetInt32(),Is.EqualTo(-32803));
            Assert.That(rename.GetProperty("message").GetString(),Does.Contain("complete embedded-language reference resolution"));
            await Send("textDocument/formatting",new {textDocument=new {uri},options=new {tabSize=2,insertSpaces=true}},11);
            Assert.That((await Response(11)).GetProperty("result")[0].GetProperty("newText").GetString(),Does.Contain("  Properties"));
            await Send("textDocument/didSave",new {textDocument=new {uri},text=valid});
            await Diagnostics(21,false);
            if(remote is null && hasCompiler)
            {
                var fake=Path.Combine(root.FullName,"Rune","Tests","Fixtures","CompilerFixture","bin",LspTestEnvironment.Configuration,"net8.0","CompilerFixture"+(OperatingSystem.IsWindows()?".exe":""));
                await Send("workspace/didChangeConfiguration",new {settings=new {rune=new {slangCompilerPath=fake,slangDiagnostics=true,diagnosticDebounce=20,compilationTimeout=1000}}});
                await Send("textDocument/didChange",new {textDocument=new {uri,version=22},contentChanges=new[]{new {text=valid}}});
                await Diagnostics(22,false);
                var wait=Stopwatch.StartNew();
                while(!File.Exists(compilerPidFile)&&wait.Elapsed<TimeSpan.FromSeconds(5))await Task.Delay(10,timeout.Token);
                Assert.That(File.Exists(compilerPidFile),Is.True,"The external compiler must actually be running for the responsiveness check.");
                var responsive=Stopwatch.StartNew();
                await Send("textDocument/completion",new {textDocument=new {uri},position=comparison},6);
                await Response(6);
                Assert.That(responsive.Elapsed,Is.LessThan(TimeSpan.FromSeconds(1)),"A hung compiler blocked LSP requests.");
                var deadline=await Diagnostics(22,true);
                Assert.That(deadline.GetProperty("params").GetProperty("diagnostics").EnumerateArray().Any(item=>item.GetProperty("message").GetString()!.Contains("timed out",StringComparison.Ordinal)),Is.True);
                await Send("workspace/didChangeConfiguration",new {settings=new {rune=new {slangCompilerPath=tool,slangDiagnostics=true,diagnosticDebounce=20,compilationTimeout=10000}}});
                await Send("textDocument/didChange",new {textDocument=new {uri,version=23},contentChanges=new[]{new {text=valid}}});
                await Diagnostics(23,false);
            }
            await Send("textDocument/didClose",new {textDocument=new {uri}});
            await Cleared(uri);
            await Send("shutdown",new { },99); var shutdown=await Response(99); Assert.That(shutdown.GetProperty("result").ValueKind,Is.EqualTo(JsonValueKind.Null));
            await Send("exit",new { }); await process.WaitForExitAsync(timeout.Token); Assert.That(process.ExitCode,Is.Zero,await errors);

            Task Send(string method,object parameters,int? id=null)=>id is null ? client.SendAsync(new {jsonrpc="2.0",method,@params=parameters}) : client.SendAsync(new {jsonrpc="2.0",id,method,@params=parameters});
            async Task<JsonElement> Response(int id,bool expectError=false)
            {
                while(true)
                {
                    var message=(await client.ReadAsync(timeout.Token))!.Value;
                    if(message.TryGetProperty("id",out var responseId) && responseId.GetInt32()==id) { Assert.That(message.TryGetProperty("error",out var error),Is.EqualTo(expectError),error.ValueKind==JsonValueKind.Undefined?"":error.ToString()); return message; }
                    if(message.TryGetProperty("params",out var parameters) && parameters.TryGetProperty("version",out var version)) Assert.That(version.GetInt32(),Is.GreaterThanOrEqualTo(21),"An obsolete result arrived after version 21 was published.");
                }
            }
            async Task<JsonElement> Diagnostics(int version,bool error,string? documentUri=null)
            {
                while(true)
                {
                    var message=(await client.ReadAsync(timeout.Token))!.Value;
                    if(!message.TryGetProperty("method",out var method) || method.GetString()!="textDocument/publishDiagnostics") continue;
                    var parameters=message.GetProperty("params");
                    if(parameters.GetProperty("uri").GetString()!=(documentUri??uri))continue;
                    if(parameters.TryGetProperty("version",out var actual) && actual.GetInt32()==version &&
                        parameters.GetProperty("diagnostics").EnumerateArray().Any(item=>item.GetProperty("severity").GetInt32()==1)==error) return message;
                }
            }
            async Task Cleared(string documentUri)
            {
                while(true)
                {
                    var message=(await client.ReadAsync(timeout.Token))!.Value;
                    if(message.TryGetProperty("method",out var method) && method.GetString()=="textDocument/publishDiagnostics" && message.GetProperty("params").GetProperty("uri").GetString()==documentUri && !message.GetProperty("params").TryGetProperty("version",out _))
                    {Assert.That(message.GetProperty("params").GetProperty("diagnostics").GetArrayLength(),Is.Zero);return;}
                }
            }
        }
        finally { if(!process.HasExited) {process.Kill(true);await process.WaitForExitAsync();} if(File.Exists(compilerPidFile))File.Delete(compilerPidFile); }
    }
}
