using System.Diagnostics;
using System.Text.Json;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture,NonParallelizable]
public class RuneCompilerProcessTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void FloodedPipesAndHungChildProcessAreCancelledAndCleanedUp(bool cancel)
    {
        var root=new DirectoryInfo(AppContext.BaseDirectory);
        while(root is not null && !Directory.Exists(Path.Combine(root.FullName,"Rune","Tests","Fixtures","CompilerFixture")))root=root.Parent;
        Assert.That(root,Is.Not.Null);
        var fixture=Path.Combine(root!.FullName,"Rune","Tests","Fixtures","CompilerFixture","bin","Release","net8.0","CompilerFixture"+(OperatingSystem.IsWindows()?".exe":""));
        Assert.That(File.Exists(fixture),Is.True,"Build CompilerFixture before process tests.");
        var pidFile=Path.Combine(Path.GetTempPath(),"rune-process-"+Guid.NewGuid().ToString("N")+".json");
        var old=Environment.GetEnvironmentVariable("RUNE_COMPILER_PID_FILE");
        Environment.SetEnvironmentVariable("RUNE_COMPILER_PID_FILE",pidFile);
        try
        {
            using var cancellation=new CancellationTokenSource(cancel?TimeSpan.FromSeconds(1):TimeSpan.FromSeconds(20));
            var compiler=new VulkanSlangShaderCompiler(fixture,null,null,false,new() {Timeout=TimeSpan.FromSeconds(cancel?15:1)});
            var request=new ShaderCompilationRequest(new("Vulkan",ShaderArtifactFormat.SpirV),new(ShaderType.FragmentShader,ShaderSourceLanguage.Slang,"main",null,"float4 main():SV_Target { return 1; }"));
            var timer=Stopwatch.StartNew();
            if(cancel)Assert.Throws<OperationCanceledException>((Action)(()=>compiler.Compile(request,cancellation.Token)));
            else
            {
                var error=Assert.Throws<ShaderCompilationException>((Action)(()=>compiler.Compile(request,cancellation.Token)));
                Assert.That(error!.Message,Does.Contain("RUNE_STDERR_PRESERVED"));
            }
            Assert.That(timer.Elapsed,Is.LessThan(TimeSpan.FromSeconds(8)));
            Assert.That(File.Exists(pidFile),Is.True,"Both stdout/stderr must drain enough for the fixture to spawn its child.");
            using var state=JsonDocument.Parse(File.ReadAllText(pidFile));
            foreach(var pidValue in state.RootElement.GetProperty("pids").EnumerateArray())
            {
                var pid=pidValue.GetInt32();
                try { using var process=Process.GetProcessById(pid); Assert.That(process.HasExited,Is.True,$"Compiler process {pid} leaked."); }
                catch(ArgumentException) { }
            }
            Assert.That(Directory.Exists(state.RootElement.GetProperty("temporaryDirectory").GetString()),Is.False,"Compilation temp directory leaked.");
        }
        finally {Environment.SetEnvironmentVariable("RUNE_COMPILER_PID_FILE",old);if(File.Exists(pidFile))File.Delete(pidFile);}
    }
}
