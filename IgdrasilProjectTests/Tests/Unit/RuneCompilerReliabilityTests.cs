using System.Diagnostics;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneCompilerReliabilityTests
{
    [TestCase("float4 main():SV_Target { return UndefinedName; }")]
    [TestCase("float4 main():SV_Target { return float4(1,0,0,1) }")]
    [TestCase("float4 main():SV_Target { NoSuchType value; return value; }")]
    [TestCase("float4 main():SV_Target { float value=1; float value=2; return value; }")]
    [TestCase("float4 main():SV_Target { switch(float2(1,2)) { case 0: return 0; } return 1; }")]
    [TestCase("float4 main():SV_Target { return MissingTexture.Load(int3(0)); }")]
    [TestCase("float4 main():SV_Target { return 1;")]
    public void InvalidSlangReturnsDiagnosticsAndDoesNotPoisonNextCompilation(string code)
    {
        var tool=Tool(); var compiler=new VulkanSlangShaderCompiler(tool,null,cacheEnabled:false);
        var clock=Stopwatch.StartNew();
        var error=Assert.Throws<ShaderCompilationException>((Action)(()=>compiler.Compile(Request(code))));
        Assert.That(error!.Message,Does.Contain("error"));
        Assert.That(clock.Elapsed,Is.LessThan(TimeSpan.FromSeconds(10)));
        Assert.That(compiler.Compile(Request("float4 main():SV_Target { return 1; }")).Artifacts[0].Data,Is.Not.Empty);
    }
    [Test]
    public void DeadlineAndCancellationReturnControlAndAllowSubsequentValidCompilation()
    {
        var tool=Tool();
        var compiler=new VulkanSlangShaderCompiler(tool,null,null,false,new() { Timeout=TimeSpan.FromMilliseconds(1) });
        var error=Assert.Throws<ShaderCompilationException>((Action)(()=>compiler.Compile(Request("float4 main():SV_Target { return 1; }"))));
        Assert.That(error!.Message,Does.Contain("timed out"));
        using var cancellation=new CancellationTokenSource(); cancellation.Cancel();
        Assert.Throws<OperationCanceledException>((Action)(()=>compiler.Compile(Request("float4 main():SV_Target { return 1; }"),cancellation.Token)));
        Assert.That(new VulkanSlangShaderCompiler(tool).Compile(Request("float4 main():SV_Target { return 1; }")).Artifacts,Has.Count.EqualTo(1));
    }
    private static string Tool()
    {
        var tool=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if(string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires the real Slang compiler.");
        return tool!;
    }
    private static ShaderCompilationRequest Request(string code) => new(new ShaderCompilationTarget("Vulkan",ShaderArtifactFormat.SpirV),
        new ShaderStageDefinition(ShaderType.FragmentShader,ShaderSourceLanguage.Slang,"main",null,code));
}
