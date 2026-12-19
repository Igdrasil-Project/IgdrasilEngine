using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture, NonParallelizable]
public sealed class ForgeVolumeReconstructionTests
{
    [TestCase(ForgeVolumeDepthEncoding.Perspective)]
    [TestCase(ForgeVolumeDepthEncoding.Reciprocal)]
    [Apartment(ApartmentState.STA)]
    public void ReconstructionFiltersOpticalStateBeforeComposingWithoutClippingHdr(ForgeVolumeDepthEncoding encoding)
    {
        if (!OperatingSystem.IsWindows() || !NativeLibrary.TryLoad("Bifrost", out var library))
        {
            Assert.Ignore("Native Bifrost unavailable.");
            return;
        }
        NativeLibrary.Free(library);
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");

        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            using var context = ForgeContext.CreateVulkan(validation: true);
            using var window = context.OpenWindow(new() { Width = 64, Height = 64, Title = "Forge volume reconstruction" });
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang!);
            using var reconstruction = ForgeVolumePass.CreateReconstruction(context, compiler);
            reconstruction.DepthEncoding = encoding;
            using var opticalInput = context.CreateRenderPipeline(RuneShaderDefinition.Parse(OpticalInput), compiler);
            using var readback = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Readback), compiler);
            using var scene = context.CreateRenderTarget(new(5, 3) { ColorFormat = ForgeRenderTargetColorFormat.Rgba16Float });
            using var output = context.CreateRenderTarget(new(5, 3)
            {
                ColorFormat = ForgeRenderTargetColorFormat.Rgba16Float,
                DepthFormat = ForgeRenderTargetDepthFormat.None
            });
            using var transmittance = context.CreateTexture(2, 1, [64, 128, 255, 255, 255, 64, 128, 255], false);
            using var referenceDepth = context.CreateTexture(2, 1, [153, 0, 0, 255, 255, 0, 0, 255], false);
            var view = new ForgeView { ClearColor = new(.4f, .4f, .4f, 1) };
            float[] Render(ForgeVolumeSpatialFilter filter, float sceneDepth)
            {
                Assert.That(window.Update(), Is.True);
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame.");
                opticalInput.Execute(frame, 2, 1);
                using var radiance = opticalInput.GetColorTexture("Input");
                frame.SetView(view);
                frame.BeginPass(scene, new() { ClearDepth = sceneDepth });
                frame.EndPass();
                reconstruction.Filter = filter;
                reconstruction.Record(frame, scene, view, radiance, transmittance, referenceDepth, output);
                using var color = output.GetColorTexture();
                readback.Parameters.SetTexture("Optical", color);
                readback.Execute(frame, 5, 3);
                frame.Present();
                var result = readback.ReadColorUint32("Data");
                return result.Skip((5 + 2) * 4).Take(4).Select(BitConverter.UInt32BitsToSingle).ToArray();
            }

            var bilinear = Render(ForgeVolumeSpatialFilter.Bilinear, .6f);
            var nearest = Render(ForgeVolumeSpatialFilter.Nearest, .6f);
            var depthAware = Render(ForgeVolumeSpatialFilter.DepthAware, .6f);
            var background = Render(ForgeVolumeSpatialFilter.DepthAware, 1);
            Assert.That(bilinear, Is.EqualTo(new[] { 2.25f, 1.15f, 1.05f, 1 }).Within(.004));
            Assert.That(nearest, Is.EqualTo(new[] { .4f, 2.1f, 1.7f, 1 }).Within(.004));
            Assert.That(depthAware, Is.EqualTo(new[] { 4.1f, .2f, .4f, 1 }).Within(.004));
            Assert.That(background, Is.EqualTo(nearest));
            Assert.That(errors, Is.Empty);
        }
        finally { ForgeLogging.SetCallback(null); }
    }

    private const string OpticalInput = """"
        Shader "Tests/ReconstructionInput"
        {
            RenderTarget "Input"
            {
                ColorFormats Rgba16Float
                DepthFormat None
            }
            Pass "Fill"
            {
                Draw Fullscreen
                Target "Input"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    float4 main(float4 position : SV_Position) : SV_Target {
                        return position.x < 1 ? float4(4, 0, 0, 1) : float4(0, 2, 1.5, 1);
                    }
                """
            }
        }
        """";

    private const string Readback = """"
        Shader "Tests/ReconstructionReadback"
        {
            Properties
            {
                Texture2D Optical = ""
            }
            RenderTarget "Data"
            {
                ColorFormats Rgba32Uint
                DepthFormat None
            }
            Pass "Copy"
            {
                Draw Fullscreen
                Target "Data"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    uint4 main(float4 position : SV_Position) : SV_Target {
                        return asuint(Optical.Load(int3(position.xy, 0)));
                    }
                """
            }
        }
        """";
}
