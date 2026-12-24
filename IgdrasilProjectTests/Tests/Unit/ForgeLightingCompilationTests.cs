using System.Runtime.InteropServices;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilProjectTests.Tests.Integration;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ForgeLightingCompilationTests
{
    [Test]
    public void ShadersWithoutLightingKeepTheirOriginalDescriptorSetRequirements()
    {
        var compilerPath=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(compilerPath) || !File.Exists(compilerPath)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        var compiler=VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compilerPath);
        var material=compiler.Compile(RuneShaderDefinition.Parse(ForgeAutomaticPassScenario.Source),"Geometry");
        foreach (var module in new[] { material.Vertex.Code,material.Fragment.Code })
        {
            var words=MemoryMarshal.Cast<byte,uint>(module);
            for (var index=5;index<words.Length;)
            {
                var count=(int)(words[index]>>16);
                Assert.That(count>0 && index+count<=words.Length,Is.True);
                Assert.That((words[index]&65535)==71 && count==4 && words[index+2]==34 && words[index+3]==1,Is.False,"An unrelated shader retained scene descriptors.");
                index+=count;
            }
        }
    }
    [Test]
    public void ActualSpirVMatchesNativeLightStrideAndSceneUniformOffsets()
    {
        var compilerPath=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(compilerPath) || !File.Exists(compilerPath)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        var compiler=VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compilerPath);
        Check(compiler.Compile(RuneShaderDefinition.Parse(ForgeLightingScenario.Source)).Fragment.Code);
        Check(compiler.CompileCompute(RuneShaderDefinition.Parse(ForgeLightingScenario.ComputeSource),"Compute").Shader.Code);
    }
    private static void Check(byte[] module)
    {
        var words=MemoryMarshal.Cast<byte,uint>(module);
        var members=new Dictionary<uint,Dictionary<uint,uint>>(); var hasStride=false; var hasSceneSet=false;
        for (var index=5;index<words.Length;)
        {
            var count=(int)(words[index]>>16); var opcode=words[index]&65535;
            Assert.That(count>0 && index+count<=words.Length,Is.True,"Malformed SPIR-V.");
            if (opcode==71 && count==4)
            {
                hasStride |= words[index+2]==6 && words[index+3]==64;
                hasSceneSet |= words[index+2]==34 && words[index+3]==1;
            }
            if (opcode==72 && count==5 && words[index+3]==35)
            {
                if (!members.TryGetValue(words[index+1],out var fields)) members.Add(words[index+1],fields=[]);
                fields[words[index+2]]=words[index+4];
            }
            index+=count;
        }
        Assert.That(hasStride && hasSceneSet,Is.True,"Expected reserved set 1 and 64-byte structured stride.");
        Assert.That(members.Values.Any(fields => fields.Count==4 && fields.GetValueOrDefault(0u,uint.MaxValue)==0 && fields.GetValueOrDefault(1u)==16 && fields.GetValueOrDefault(2u)==32 && fields.GetValueOrDefault(3u)==48),Is.True,"RuneLightData offsets.");
        Assert.That(members.Values.Any(fields => fields.Count==4 && fields.GetValueOrDefault(0u,uint.MaxValue)==0 && fields.GetValueOrDefault(1u)==64 && fields.GetValueOrDefault(2u)==80 && fields.GetValueOrDefault(3u)==96),Is.True,"Scene uniform offsets.");
    }
}
