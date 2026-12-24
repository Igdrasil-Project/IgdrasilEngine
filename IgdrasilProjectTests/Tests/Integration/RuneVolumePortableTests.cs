using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;
using IgdrasilEngine.Engine.Mathematics.Matrices;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture, NonParallelizable, Category("RuneGpu")]
public class RuneVolumePortableTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void OverlappingMediaMatchAnalyticalSolutionAfterBinaryRoundTrip(bool reverse)
    {
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires native Forge and IGDRASIL_TEST_SLANGC.");
        var dir = Directory.CreateTempSubdirectory("rune-volume-portable-");
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(m => { if (m.Level >= ForgeLogLevel.Error) errors.Enqueue(m.Message); });
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "media.runemodule"), """"
                Module "Test/Media"
                {
                    InstanceProperties { Float Density = 0.25 }
                    Source = """
                        struct Optical { float extinction; float emission; };
                        interface IMedium { Optical Sample(uint index); }
                        struct A : IMedium {
                            Optical Sample(uint index) {
                                InstanceProperties p = GetInstanceProperties(index);
                                Optical o; o.extinction = p.Density; o.emission = 0.1; return o;
                            }
                        };
                        struct B : IMedium {
                            Optical Sample(uint index) {
                                InstanceProperties p = GetInstanceProperties(index);
                                Optical o; o.extinction = p.Density; o.emission = 0.2; return o;
                            }
                        };
                    """
                }
                """");
            File.WriteAllText(Path.Combine(dir.FullName, "base.runebase"), Base);
            var definition = RuneShaderDefinition.Parse("""
                Shader "Test/Concrete" Extends "base.runebase"
                {
                    Implements "Sample" With "Test::Media::A" At 2
                    Implements "Sample" With "Test::Media::B" At 5
                }
                """, Path.Combine(dir.FullName, "root.rune"));
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang);
            var compiled = compiler.Precompile(definition);
            var id = Guid.NewGuid(); var bundle = new AssetBundle();
            bundle.Serialize(id, compiled);
            var serializer = new AssetBundleBinarySerializer();
            var restored = (SpirVShaderDefinition)serializer.Deserialize(serializer.Serialize(bundle))!.Deserialize(id)!;
            using var context = ForgeContext.CreateVulkan(true);
            using var window = context.OpenWindow(new() { Width = 32, Height = 32, Title = "Rune portable volume" });
            using var volumes = new ForgeVolumePass(context, compiler);
            using var pipeline = context.CreateRenderPipeline(restored,
                VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(Path.Combine(dir.FullName, "missing-slang")));
            using var a = pipeline.CreateInstance("Test::Media::A");
            using var b = pipeline.CreateInstance("Test::Media::B");
            b.SetFloat("Density", 0.5f);
            const int size = 17;
            using var scene = context.CreateRenderTarget(new(size, size) { DepthFormat = ForgeRenderTargetDepthFormat.Depth32FloatStencil8 });
            var view = new ForgeView();
            ForgeVolume[] items = [ForgeVolume.FromInstance(1, FMatrix4x4.TranslationMatrix(new(0,0,-3)), new(default,2), a),
                ForgeVolume.FromInstance(2, FMatrix4x4.TranslationMatrix(new(0,0,-5)), new(default,2), b)];
            if (reverse) Array.Reverse(items);
            using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No frame acquired.");
            frame.SetView(view); frame.BeginPass(scene); frame.EndPass();
            volumes.RecordVolumes(frame, scene, view, items);
            volumes.Bind(pipeline.Parameters);
            pipeline.ExecuteWithTargets(frame, size, size, new Dictionary<string, ForgeRenderTarget> { ["Scene"] = scene }, view: view);
            frame.Present();
            var pixels = pipeline.ReadColorRgba8("Output");
            var center = (size / 2 * size + size / 2) * 4;
            double t = 1, l = 0;
            foreach (var (extinction, emission) in new[] { (0.25, 0.1), (0.75, 0.3), (0.5, 0.2) })
            {
                var segmentT = Math.Exp(-2 * extinction);
                l += t * emission / extinction * (1 - segmentT); t *= segmentT;
            }
            Assert.That(pixels[center], Is.EqualTo(Math.Round(l * 255)).Within(2), "Radiance");
            Assert.That(pixels[center + 1], Is.EqualTo(Math.Round(t * 255)).Within(2), "Transmittance");
            Assert.That(pixels[center + 2], Is.EqualTo(2), "Interval count");
        }
        finally { ForgeLogging.SetCallback(null); dir.Delete(true); }
        Assert.That(errors, Is.Empty);
    }

    private const string Base = """"
        Abstract Shader "Test/Base"
        {
            Import "media.runemodule"
            Requires "Sample" As "Test::Media::IMedium"
            Dispatch "Sample" Takes "uint" Returns "Test::Media::Optical" Calls "Sample"
            Properties
            {
                UInt VolumeDepthEncoding = 0
                UIntTexture2D VolumeIntervals0 = ""
                UIntTexture2D VolumeIntervals1 = ""
                UIntTexture2D VolumeIntervals2 = ""
                UIntTexture2D VolumeIntervals3 = ""
                UIntTexture2D VolumeIntervals4 = ""
                UIntTexture2D VolumeDescriptors = ""
            }
            RenderTarget "Scene"
            {
                External On
                ColorFormats Rgba8
                DepthFormat Depth32FloatStencil8
            }
            RenderTarget "Output" { ColorFormats Rgba8 }
            Pass "Integrate"
            {
                Draw Fullscreen
                Target "Output"
                InputDepth "Scene"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    float4 main(float4 position : SV_Position) : SV_Target {
                        uint2 pixel = uint2(position.xy);
                        uint count = RuneGetVolumeIntervalCount(pixel);
                        if (count != 2) return float4(0,0,float(count)/255,1);
                        RuneVolumeInterval a = RuneGetVolumeInterval(pixel,0);
                        RuneVolumeInterval b = RuneGetVolumeInterval(pixel,1);
                        RuneVolumeDescriptor da = RuneGetVolumeDescriptor(a.DescriptorIndex);
                        RuneVolumeDescriptor db = RuneGetVolumeDescriptor(b.DescriptorIndex);
                        Test::Media::Optical oa, ob;
                        if (!RuneContracts::Sample(da.MediumImplementationID, da.MediumInstanceIndex, oa)) return 0;
                        if (!RuneContracts::Sample(db.MediumImplementationID, db.MediumInstanceIndex, ob)) return 0;
                        float lengths[3] = { b.EntryDistance-a.EntryDistance, a.ExitDistance-b.EntryDistance, b.ExitDistance-a.ExitDistance };
                        float ext[3] = { oa.extinction, oa.extinction+ob.extinction, ob.extinction };
                        float em[3] = { oa.emission, oa.emission+ob.emission, ob.emission };
                        float t=1, l=0;
                        for (int i=0; i<3; ++i) {
                            float st=exp(-ext[i]*lengths[i]);
                            l += t*em[i]/ext[i]*(1-st); t *= st;
                        }
                        return float4(l,t,float(count)/255,1);
                    }
                """
            }
        }
        """";
}
