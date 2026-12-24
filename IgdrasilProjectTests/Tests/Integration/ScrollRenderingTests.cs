using System.Collections.Concurrent;
using IgdrasilEngine.Editor.Build;
using IgdrasilEngine.Engine;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.IO;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;
using IgdrasilEngine.Engine.Rendering;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class ScrollRenderingTests
{
    [Test]
    public async Task PackagedScrollInstancesRenderGraphicsComputeAndEffectWithIndependentParameters()
    {
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(slang) || !File.Exists(slang)) Assert.Ignore("Requires the native Forge Vulkan integration environment.");
        var directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "scroll-gpu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            var package = new ProjectAssetPackager().Pack(new AssetPackRequest
            {
                AssetDirectory = Path.Combine(TestContext.CurrentContext.TestDirectory, "Assets/Scroll"),
                OutputDirectory = directory, RootBundleName = "assets.bin",
                VulkanShaderCompiler = VulkanShaderCompilerLibraryFactory.CreateDefault(slang!)
            });
            var bundle = new AssetBundleBinarySerializer().Deserialize(File.ReadAllBytes(package))!;
            var registry = (AssetRegistry)bundle.Deserialize(Guid.Empty)!;
            foreach (var item in registry.Items) Igdrasil.AssetManager.LoadAsset(item.AssetPath, bundle.Deserialize(item.Guid)!);
            var configuration = await Igdrasil.AssetManager.LoadScrollAsync("Materials/PackedMaterial");
            Assert.That(configuration.Dependencies, Does.Contain("Textures/Packed"));
            using var context = ForgeContext.CreateVulkan(true);
            using var window = context.OpenWindow(new() {Width = 32, Height = 32, Title = "Packaged Scroll validation"});
            using var cache = new ForgeAssetCache();
            // A nonexistent compiler guarantees no Slang compilation is performed while creating
            // either instance or changing ordinary values: the packaged programs are reused.
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler("must-not-be-invoked-scroll-test");
            using var first = cache.CreateScrollPipeline(Igdrasil.AssetManager, "Materials/PackedMaterial", context, compiler);
            using var second = cache.CreateScrollPipeline(Igdrasil.AssetManager, "Materials/PackedMaterial", context, compiler);
            first.Parameters.SetFloat("Gain", 0.75f);
            using var effectPipeline = cache.CreateScrollPipeline(Igdrasil.AssetManager, "Effects/SSRLow", context, compiler);
            var effect = new ScenePostEffect(effectPipeline);
            using var previous = context.CreateRenderTarget(new(8, 8));
            using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No frame."))
            {
                first.Execute(frame, 8, 8); second.Execute(frame, 8, 8);
                frame.BeginPass(previous); frame.EndPass();
                effect.Pipeline.ExecuteWithTargets(frame, 8, 8, new Dictionary<string, ForgeRenderTarget> { ["Previous"] = previous });
                frame.Present();
            }
            Assert.That(first.ReadColorRgba8("Image")[0], Is.EqualTo(191).Within(2));
            Assert.That(second.ReadColorRgba8("Image")[0], Is.EqualTo(64).Within(2));
            Assert.That(second.ReadColorRgba8("Image")[2], Is.EqualTo(128).Within(2), "Textual Z selects the zero-based packed channel 2.");
            Assert.That(configuration.EffectiveParameters["Gain"].Value, Is.EqualTo(0.25f));
            Assert.That(errors, Is.Empty, string.Join("\n", errors));
        }
        finally { ForgeLogging.SetCallback(null); Igdrasil.AssetManager.Clear(); Directory.Delete(directory, true); }
    }
}
