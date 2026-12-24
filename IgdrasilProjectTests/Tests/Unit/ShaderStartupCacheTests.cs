using System.Diagnostics;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ShaderStartupCacheTests
{
    [Test]
    public void PersistentCacheAvoidsCompilerLaunchAndInvalidatesSourceOptionsAndCorruption()
    {
        var tool=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        var folder=Path.Combine(TestContext.CurrentContext.WorkDirectory,"shader-cache-"+Guid.NewGuid().ToString("N"));
        try
        {
            var request=Request("float4 main() : SV_Target { return float4(1,0,0,1); }");
            var first=new VulkanSlangShaderCompiler(tool!,null,folder);
            var timer=Stopwatch.StartNew(); var expected=first.Compile(request).Artifacts[0].Data; var cold=timer.Elapsed;
            var warm=new VulkanSlangShaderCompiler(tool!,null,folder);
            timer.Restart(); var actual=warm.Compile(request).Artifacts[0].Data; var cached=timer.Elapsed;
            Assert.That(actual,Is.EqualTo(expected)); Assert.That(warm.CacheHits,Is.EqualTo(1)); Assert.That(warm.CompilerInvocations,Is.Zero);
            TestContext.Out.WriteLine($"Shader cold: {cold.TotalMilliseconds:F1} ms; persistent hit: {cached.TotalMilliseconds:F1} ms");
            warm.Compile(Request("float4 main() : SV_Target { return float4(0,1,0,1); }"));
            Assert.That(warm.CompilerInvocations,Is.EqualTo(1),"Changed source must compile.");
            warm.Compile(Request(request.SourceCode!,optimize:false));
            Assert.That(warm.CompilerInvocations,Is.EqualTo(2),"Changed compiler options must compile.");
            foreach (var file in Directory.GetFiles(folder,"*.json")) File.WriteAllText(file,"corrupt");
            warm.Compile(request); Assert.That(warm.CompilerInvocations,Is.EqualTo(3),"Corrupt cache must recover through real compilation.");
            var unavailable=Path.Combine(folder,"not-a-directory"); File.WriteAllText(unavailable,"file");
            new VulkanSlangShaderCompiler(tool!,null,unavailable).Compile(request);
            var disabled=new VulkanSlangShaderCompiler(tool!,null,folder,cacheEnabled:false);
            disabled.Compile(request); Assert.That(disabled.CacheHits,Is.Zero); Assert.That(disabled.CompilerInvocations,Is.EqualTo(1));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder,true); }
    }
    [Test]
    public void SelfContainedStagesReuseCacheWithOrWithoutIncludeDirectories()
    {
        var tool = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "shader-search-paths-" + Guid.NewGuid().ToString("N"));
        try
        {
            var code = "float4 main() : SV_Target { return float4(1,0,0,1); }";
            var runtimeRequest = Request(code);
            var buildRequest = new ShaderCompilationRequest(runtimeRequest.Target, runtimeRequest.Stage)
            {
                IncludeDirectories = [folder]
            };
            var build = new VulkanSlangShaderCompiler(tool!, null, folder);
            var built = build.Compile(buildRequest).Artifacts[0].Data;
            Assert.That(build.CompilerInvocations, Is.EqualTo(1));

            var runtime = new VulkanSlangShaderCompiler(tool!, null, folder);
            Assert.That(runtime.Compile(runtimeRequest).Artifacts[0].Data, Is.EqualTo(built));
            Assert.That(runtime.CacheHits, Is.EqualTo(1));
            Assert.That(runtime.CompilerInvocations, Is.Zero);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Test]
    public void ExternalStageCacheTracksFileContentsEvenWithUnchangedTimestamp()
    {
        var tool = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "shader-source-file-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var source = Path.Combine(folder, "stage.slang");
            File.WriteAllText(source, "float4 main() : SV_Target { return float4(1,0,0,1); }");
            var timestamp = File.GetLastWriteTimeUtc(source);
            var request = new ShaderCompilationRequest(new ShaderCompilationTarget("Vulkan", ShaderArtifactFormat.SpirV),
                new ShaderStageDefinition(ShaderType.FragmentShader, ShaderSourceLanguage.Slang, "main", source, null));
            var cache = Path.Combine(folder, "cache");
            var original = new VulkanSlangShaderCompiler(tool!, null, cache).Compile(request).Artifacts[0].Data;

            var runtime = new VulkanSlangShaderCompiler(tool!, null, cache);
            Assert.That(runtime.Compile(request).Artifacts[0].Data, Is.EqualTo(original));
            Assert.That(runtime.CompilerInvocations, Is.Zero);

            File.WriteAllText(source, "float4 main() : SV_Target { return float4(0,1,0,1); }");
            File.SetLastWriteTimeUtc(source, timestamp);
            Assert.That(runtime.Compile(request).Artifacts[0].Data, Is.Not.EqualTo(original));
            Assert.That(runtime.CompilerInvocations, Is.EqualTo(1));
            Assert.That(runtime.CacheHits, Is.EqualTo(1));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Test]
    public void IncludeChangesAreCompiledInsteadOfReusingAnUntrackedDependency()
    {
        var tool = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory,"shader-includes-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var header = Path.Combine(folder,"color.slang");
            File.WriteAllText(header,"static const float4 color = float4(1,0,0,1);");
            var request = new ShaderCompilationRequest(new ShaderCompilationTarget("Vulkan",ShaderArtifactFormat.SpirV),
                new ShaderStageDefinition(ShaderType.FragmentShader,ShaderSourceLanguage.Slang,"main",null,
                    "#include \"color.slang\"\nfloat4 main() : SV_Target { return color; }")) { IncludeDirectories = [folder] };
            var compiler = new VulkanSlangShaderCompiler(tool!,null,Path.Combine(folder,"cache"));
            var before = compiler.Compile(request).Artifacts[0].Data;
            File.WriteAllText(header,"static const float4 color = float4(0,1,0,1);");
            var after = compiler.Compile(request).Artifacts[0].Data;
            Assert.That(after,Is.Not.EqualTo(before));
            Assert.That(compiler.CacheHits,Is.Zero);
            Assert.That(compiler.CompilerInvocations,Is.EqualTo(2));
        }
        finally { Directory.Delete(folder,true); }
    }
    [Test]
    public void WaitCallbackCanCancelARealCompilerProcessAndCleanupItsTemporaryFiles()
    {
        var tool=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        var callbacks=0;
        var compiler=new VulkanSlangShaderCompiler(tool!,() => { if (++callbacks==2) throw new OperationCanceledException("Expected startup cancellation."); },cacheEnabled:false);
        Assert.Throws<OperationCanceledException>((Action)(() => compiler.Compile(Request("float4 main() : SV_Target { return 1; }"))));
        Assert.That(compiler.CompilerInvocations,Is.EqualTo(1));
    }
    private static ShaderCompilationRequest Request(string code, bool optimize=true) => new(
        new ShaderCompilationTarget("Vulkan",ShaderArtifactFormat.SpirV,optimize:optimize),
        new ShaderStageDefinition(ShaderType.FragmentShader,ShaderSourceLanguage.Slang,"main",null,code));
}
