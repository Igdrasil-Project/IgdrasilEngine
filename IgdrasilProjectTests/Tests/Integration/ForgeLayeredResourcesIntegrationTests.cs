using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class ForgeLayeredResourcesIntegrationTests
{
    private const string Source = """"
        Shader "Tests/LayeredResources"
        {
            Properties
            {
                Texture3D Volume = ""
                TextureCube Sky = ""
                StorageBuffer Words = ""
            }
            RenderTarget "Output"
            {
                ColorFormats Rgba8
                Storage On
            }
            Pass "Graphics"
            {
                Draw Fullscreen
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    float4 main() : SV_Target {
                        return float4(Volume.SampleLevel(float3(0.5, 0.5, 0.75), 0).r,
                            Sky.SampleLevel(float3(1, 0, 0), 0).g, asfloat(Words[0]), 1);
                    }
                """
            }
            Pass "Compute"
            {
                Draw Compute
                Target "Output"
                Dispatch Auto
                Compute = """
                    void main(uint3 id : SV_DispatchThreadID) {
                        RuneStore(id.xy, float4(Volume.SampleLevel(float3(0.5, 0.5, 0.75), 0).r,
                            Sky.SampleLevel(float3(1, 0, 0), 0).g, asfloat(Words[0]), 1));
                    }
                """
            }
        }
        """";

    [Test]
    public void ReadsLayeredTexturesAndKeepsStorageSnapshotsAcrossGraphicsAndCompute()
    {
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            var definition = RuneShaderDefinition.Parse(Source);
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang);
            var graphics = compiler.Compile(definition, "Graphics");
            var compute = compiler.CompileCompute(definition, "Compute");
            using var context = ForgeContext.CreateVulkan(true);
            using var window = context.OpenWindow(new() { Width = 32, Height = 32, Title = "Forge layered resources" });
            using var mesh = context.CreateMesh([
                new ForgeVertex(new(-1,-1,0),new(0,0),new(0,0,1)),
                new ForgeVertex(new(3,-1,0),new(2,0),new(0,0,1)),
                new ForgeVertex(new(-1,3,0),new(0,2),new(0,0,1))], [0u,1u,2u]);
            using var volume = context.CreateTexture3D(1, 1, 2, [0,0,0,255, 96,0,0,255]);
            byte[] faces = [0,192,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255];
            using var cube = context.CreateTextureCube(1, faces, srgb: false);
            using var before = context.CreateRenderTarget(new(8,8) { Storage = true, DepthFormat = ForgeRenderTargetDepthFormat.None });
            using var after = context.CreateRenderTarget(new(8,8) { Storage = true, DepthFormat = ForgeRenderTargetDepthFormat.None });

            foreach (var useCompute in new[] { false, true })
            {
                using ForgeParameterizedObject owner = useCompute ? context.CreateComputeProgram(compute) : context.CreateMaterial(graphics);
                Assert.Throws<ArgumentException>((Action)(() => owner.SetTexture("Volume", cube)));
                owner.SetTexture("Volume", volume);
                owner.SetTexture("Sky", cube);
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No frame acquired.");
                using (var buffer = context.CreateStorageBuffer([BitConverter.SingleToUInt32Bits(0.25f)]))
                    owner.SetStorageBuffer("Words", buffer);
                Queue(before);
                using (var buffer = context.CreateStorageBuffer([BitConverter.SingleToUInt32Bits(0.75f)]))
                    owner.SetStorageBuffer("Words", buffer);
                Queue(after);
                owner.Dispose();
                frame.Present();
                Check(before.ReadColorRgba8(), 64);
                Check(after.ReadColorRgba8(), 191);

                void Queue(ForgeRenderTarget target)
                {
                    if (owner is ForgeComputeProgram program) frame.Dispatch(program, target, 1);
                    else
                    {
                        frame.BeginPass(target);
                        frame.Draw(mesh, (ForgeMaterial)owner);
                        frame.EndPass();
                    }
                }
            }
        }
        finally { ForgeLogging.SetCallback(null); }
        Assert.That(errors, Is.Empty);
    }

    private static void Check(byte[] pixels, byte blue)
    {
        byte[] expected = [96, 192, blue, 255];
        for (var index = 0; index < pixels.Length; index++)
            if (Math.Abs(pixels[index] - expected[index % 4]) > 1)
                Assert.Fail($"Unexpected channel {index % 4}: {pixels[index]}, expected {expected[index % 4]}.");
    }
}
