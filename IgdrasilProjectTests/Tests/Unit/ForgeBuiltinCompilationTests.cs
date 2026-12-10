using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilProjectTests.Tests.Integration;
using System.Runtime.InteropServices;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ForgeBuiltinCompilationTests
{
    [Test]
    public void DimensionsAndViewCompileInVertexFragmentAndComputeWithActualSlang()
    {
        var path = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(path);
        var definition = ForgeAutomaticCameraScenario.Definition();
        var scene = compiler.Compile(definition,"Scene");
        var fullscreen = compiler.Compile(definition,"Fullscreen");
        var compute = compiler.CompileCompute(definition,"Compute");
        foreach (var module in new[] { scene.Vertex.Code,scene.Fragment.Code,fullscreen.Vertex.Code,fullscreen.Fragment.Code,compute.Shader.Code })
            Assert.That(HasExpectedCameraLayout(module),Is.True,"SPIR-V camera members must match native offsets 0,240,368,384.");
    }

    private static bool HasExpectedCameraLayout(byte[] module)
    {
        var words = MemoryMarshal.Cast<byte,uint>(module);
        var offsets = new Dictionary<uint,Dictionary<uint,uint>>();
        for (var index = 5; index < words.Length;)
        {
            var count = (int)(words[index] >> 16); var opcode = words[index] & 0xffff;
            if (count < 1 || index+count > words.Length) throw new InvalidOperationException("Malformed compiled SPIR-V.");
            // OpMemberDecorate %struct member Offset literal.
            if (opcode == 72 && count == 5 && words[index+3] == 35)
            {
                if (!offsets.TryGetValue(words[index+1],out var members)) offsets.Add(words[index+1],members = []);
                members[words[index+2]] = words[index+4];
            }
            index += count;
        }
        return offsets.Values.Any(members => members.Count == 4 && members.GetValueOrDefault(0u,uint.MaxValue) == 0 &&
            members.GetValueOrDefault(1u,uint.MaxValue) == 240 && members.GetValueOrDefault(2u,uint.MaxValue) == 368 && members.GetValueOrDefault(3u,uint.MaxValue) == 384);
    }
}
