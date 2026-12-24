using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class ForgeRuneInstancesIntegrationTests
{
    [Test]
    public void ReadsVariableLayoutsAndUpdatesValuesWithoutRecompiling()
    {
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");
        var directory = Directory.CreateTempSubdirectory("forge-instances-");
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "a.runemodule"), """"
                Module "Test/A"
                {
                    InstanceProperties
                    {
                        Bool Enabled = true
                        Int Bias = -2
                        Vector2 Pair = (0.25, 0.5)
                        Matrix2x2 Transform = Identity
                        Vector4 Color = (0, 0, 0.75, 1)
                        Float Density = 0.25
                    }
                    Source = """
                        interface IEvaluate { float Evaluate(uint index); }
                        struct Value : IEvaluate
                        {
                            float Evaluate(uint index)
                            {
                                InstanceProperties p;
                                if (!TryGetInstanceProperties(index, p)) return 0;
                                if (!p.Enabled || p.Bias != -2 || p.Transform[0][1] != 0.5 || p.Transform[1][0] != 0.25)
                                    return 0;
                                return p.Density + p.Pair.x + p.Color.z - 1;
                            }
                        };
                    """
                }
                """");
            File.WriteAllText(Path.Combine(directory.FullName, "b.runemodule"), """"
                Module "Test/B"
                {
                    Import "a.runemodule"
                    InstanceProperties
                    {
                        UInt Index = 6
                        Vector3 Value = (0, 0.5, 0)
                    }
                    Source = """
                        struct Value : Test::A::IEvaluate
                        {
                            float Evaluate(uint index)
                            {
                                InstanceProperties p;
                                return TryGetInstanceProperties(index, p) && p.Index == 6 ? p.Value.y : 0;
                            }
                        };
                    """
                }
                """");
            var shader = RuneShaderDefinition.Parse(""""
                Shader "Test/Instances"
                {
                    Import "b.runemodule"
                    Requires "Evaluate" As "Test::A::IEvaluate"
                    Dispatch "Evaluate" Takes "uint" Returns "float" Calls "Evaluate"
                    Implements "Evaluate" With "Test::B::Value" At 0
                    Implements "Evaluate" With "Test::A::Value"
                    Requires "EvaluateShared" As "Test::A::IEvaluate"
                    Dispatch "EvaluateShared" Takes "uint" Returns "float" Calls "Evaluate"
                    Implements "EvaluateShared" With "Test::A::Value"
                    Properties
                    {
                        UInt A = 0
                        UInt B = 0
                        UInt C = 0
                    }
                    RenderTarget "Output"
                    {
                        ColorFormats Rgba8
                    }
                    Pass "Read"
                    {
                        Draw Fullscreen
                        Target "Output"
                        DepthTest Off
                        DepthWrite Off
                        Fragment = """
                            float4 main() : SV_Target {
                                float x, y, z, invalid;
                                RuneContracts::Evaluate(1, A, x);
                                RuneContracts::EvaluateShared(1, B, y);
                                RuneContracts::Evaluate(0, C, z);
                                RuneContracts::Evaluate(0, A, invalid);
                                float unsupported;
                                bool found = RuneContracts::EvaluateShared(0, C, unsupported);
                                return float4(x, y, z, found ? 0 : 1 - invalid - unsupported);
                            }
                        """
                    }
                }
                """", Path.Combine(directory.FullName, "instances.rune"));
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang);
            var shaderId = Guid.NewGuid();
            var bundle = new AssetBundle();
            bundle.Serialize(shaderId, compiler.Precompile(shader));
            var serializer = new AssetBundleBinarySerializer();
            var packed = serializer.Deserialize(serializer.Serialize(bundle))!;
            var compiled = (IShaderDefinitionSource)packed.Deserialize(shaderId)!;
            Assert.That(compiled.InstanceSchemas, Has.Count.EqualTo(2));
            using var context = ForgeContext.CreateVulkan(true);
            using var window = context.OpenWindow(new() { Width = 32, Height = 32, Title = "Forge Rune instances" });
            using var pipeline = context.CreateRenderPipeline(compiled, compiler);
            using var a = pipeline.CreateInstance("Test::A::Value");
            using var b = pipeline.CreateInstance("Test::A::Value");
            using var c = pipeline.CreateInstance("Test::B::Value");
            Assert.That(pipeline.GetImplementationId("Test::A::Value"), Is.EqualTo(1u));
            Assert.That(pipeline.GetImplementationId("Test::A::Value", "EvaluateShared"), Is.EqualTo(1u));
            Assert.That(a.Get<float>("Density"), Is.EqualTo(0.25f));
            Assert.That(c.Get<uint>("Index"), Is.EqualTo(6u));
            Assert.Throws<ArgumentException>((Action)(() => a.Set("Density", 2)));
            Assert.Throws<KeyNotFoundException>((Action)(() => a.SetFloat("Missing", 1)));
            b.SetFloat("Density", 0.75f);
            var matrix = new FMatrix2x2(1f, 0.5f, 0.25f, 1f);
            a.Set("Transform", matrix);
            b.Set("Transform", matrix);
            Assert.That(a.Get<FMatrix2x2>("Transform"), Is.EqualTo(matrix));
            pipeline.Parameters.SetUInt("A", a.InstanceIndex);
            pipeline.Parameters.SetUInt("B", b.InstanceIndex);
            pipeline.Parameters.SetUInt("C", c.InstanceIndex);
            Check([64,191,128,255]);
            b.Reset();
            b.Set("Transform", matrix);
            Check([64,64,128,255]);
            a.Dispose();
            Assert.Throws<ObjectDisposedException>((Action)(() => a.Get<float>("Density")));
            Check([0,64,128,255]);
            using var replacement = pipeline.CreateInstance("Test::A::Value", "EvaluateShared");
            replacement.Set("Transform", matrix);
            replacement.SetFloat("Density", .5f);
            pipeline.Parameters.SetUInt("A", replacement.InstanceIndex);
            Check([128,64,128,255]);

            void Check(byte[] expected)
            {
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No frame acquired.");
                pipeline.Execute(frame, 8, 8);
                frame.Present();
                var pixel = pipeline.ReadColorRgba8("Output");
                for (var channel = 0; channel < expected.Length; channel++)
                    Assert.That(pixel[channel], Is.EqualTo(expected[channel]).Within(1));
            }
        }
        finally
        {
            ForgeLogging.SetCallback(null);
            directory.Delete(recursive: true);
        }
        Assert.That(errors, Is.Empty);
    }
}
