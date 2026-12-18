using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class ForgeFrameTimeIntegrationTests
{
    [Test]
    public void GraphicsAndComputeReadTheSameMonotonicFrameClock()
    {
        var tool = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(tool) || !File.Exists(tool))
            Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and Vulkan validation layers.");

        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            using var context = ForgeContext.CreateVulkan(validation: true);
            using var window = context.OpenWindow(new() { Width = 64, Height = 64, Title = "Rune frame time" });
            using var mesh = context.CreateMesh(
                [new(new(-1,-1,0), default, default), new(new(3,-1,0), default, default), new(new(-1,3,0), default, default)],
                [0,1,2]);
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(tool!);
            var shader = RuneShaderDefinition.Parse(Source);
            using var material = context.CreateMaterial(shader, compiler, "Graphics");
            using var white = context.GetDefaultTexture("white");
            material.SetTexture(white);
            using var program = context.CreateComputeProgram(compiler.CompileCompute(shader, "Compute"));
            var options = new ForgeRenderTargetOptions(8, 8)
            {
                ColorFormat = ForgeRenderTargetColorFormat.Rgba32Uint,
                DepthFormat = ForgeRenderTargetDepthFormat.None
            };
            using var graphics = context.CreateRenderTarget(options);
            using var compute = context.CreateRenderTarget(options with { Storage = true });
            using var restored = context.CreateRenderTarget(options);

            var first = Render();
            Assert.That(first, Is.EqualTo(new uint[] { 0, 0, 0, 1 }));
            using (var canceled = window.BeginFrame() ?? throw new InvalidOperationException("No frame to cancel."))
                canceled.Cancel();

            var next = Render();
            var overridden = Render(1234.5f);
            var held = Render(1234.5f);
            var accelerated = Render(1249.5f);
            Assert.That(BitConverter.UInt32BitsToSingle(overridden[0]), Is.EqualTo(1234.5f));
            Assert.That(held[0], Is.EqualTo(overridden[0]));
            Assert.That(BitConverter.UInt32BitsToSingle(accelerated[0]), Is.EqualTo(1249.5f));
            var time = BitConverter.UInt32BitsToSingle(next[0]);
            var delta = BitConverter.UInt32BitsToSingle(next[1]);
            using var assertions = Assert.EnterMultipleScope();
            Assert.That(time, Is.GreaterThan(0));
            Assert.That(delta, Is.GreaterThan(0).And.LessThanOrEqualTo(time));
            Assert.That(next[2], Is.EqualTo(2u), "Acquired frames count even when canceled.");
            Assert.That(next[3], Is.EqualTo(1u), "Vertex and fragment read the same values.");

            uint[] Render(float? shaderTime = null)
            {
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No frame.");
                if (shaderTime.HasValue) frame.SetView(new ForgeView { ShaderTime = shaderTime });
                frame.BeginPass(graphics);
                frame.Draw(mesh, material);
                frame.EndPass();
                frame.Dispatch(program, compute, 1);
                frame.SetView(new ForgeView());
                frame.BeginPass(restored);
                frame.Draw(mesh, material);
                frame.EndPass();
                frame.Present();
                var defaultClock = restored.ReadColorUint32()[..4];
                if (shaderTime.HasValue)
                    Assert.That(BitConverter.UInt32BitsToSingle(defaultClock[0]), Is.LessThan(shaderTime.Value));
                var pixel = graphics.ReadColorUint32()[..4];
                Assert.That(compute.ReadColorUint32()[..4], Is.EqualTo(pixel));
                return pixel;
            }
        }
        finally { ForgeLogging.SetCallback(null); }
        Assert.That(errors.ToArray(), Is.Empty);
    }

    private const string Source = """"
        Shader "Forge Frame Time"
        {
            Bindings
            {
                Engine Time -> Seconds
                Engine DeltaTime -> Step
                Engine FrameIndex -> Index
            }
            RenderTarget "Timing"
            {
                ColorFormats Rgba32Uint
                DepthFormat None
                Storage On
            }
            Pass "Graphics"
            {
                DepthTest Off
                DepthWrite Off

                Vertex = """
                    struct VertexOutput { float4 position : SV_Position; nointerpolation uint3 timing : TEXCOORD0; };
                    VertexOutput main(float3 position : POSITION)
                    {
                        VertexOutput result;
                        result.position = float4(position.xy,0,1);
                        result.timing = uint3(asuint(Seconds), asuint(Step), Index);
                        return result;
                    }
                """
                Fragment = """
                    uint4 main(nointerpolation uint3 timing : TEXCOORD0) : SV_Target0
                    {
                        uint3 captured = uint3(asuint(RuneTime), asuint(RuneDeltaTime), RuneFrameIndex);
                        return uint4(timing, all(captured == timing) ? 1u : 0u);
                    }
                """
            }
            Pass "Compute"
            {
                Draw Compute
                Target "Timing"
                Threads 8 8 1
                Dispatch Auto

                Compute = """
                    void main(uint3 id : SV_DispatchThreadID)
                    {
                        RuneStore(id.xy, uint4(asuint(RuneTime), asuint(RuneDeltaTime), RuneFrameIndex, 1));
                    }
                """
            }
        }
        """";
}
