using IgdrasilEngine.Editor.Build;
using IgdrasilEngine.Engine;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.IO;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;
using IgdrasilEngine.Engine.Rendering;

// Dedicated diagnostic shaders; this example does not change application production assets.
var source = Path.Combine(AppContext.BaseDirectory, "Assets");
var output = Path.Combine(AppContext.BaseDirectory, "dist");
var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC") ?? "slangc";
var run = args.Contains("--run");
var package = new ProjectAssetPackager().Pack(new AssetPackRequest
{
    AssetDirectory = source, OutputDirectory = output, RootBundleName = "assets.bin",
    VulkanShaderCompiler = run ? VulkanShaderCompilerLibraryFactory.CreateDefault(slang) : null
});
var bundle = new AssetBundleBinarySerializer().Deserialize(File.ReadAllBytes(package))!;
var registry = (AssetRegistry)bundle.Deserialize(Guid.Empty)!;
foreach (var item in registry.Items) Igdrasil.AssetManager.LoadAsset(item.AssetPath, bundle.Deserialize(item.Guid)!);
foreach (var item in registry.Items.Where(item => item.AssetPath.StartsWith("Materials/") || item.AssetPath.StartsWith("Effects/")))
{
    var config = Igdrasil.AssetManager.GetScroll(item.AssetPath);
    Console.WriteLine($"{config.AssetIdentity}: {config.ShaderReference}; dependencies: {string.Join(", ", config.Dependencies)}");
}
if (run)
{
    using var context = ForgeContext.CreateVulkan(true);
    using var window = context.OpenWindow(new() {Width = 64, Height = 64, Title = "Scroll diagnostic"});
    using var cache = new ForgeAssetCache();
    var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler("unused-precompiled-programs");
    using var first = cache.CreateScrollPipeline(Igdrasil.AssetManager, "Materials/PackedMaterial", context, compiler);
    using var second = cache.CreateScrollPipeline(Igdrasil.AssetManager, "Materials/PackedMaterial", context, compiler);
    first.Parameters.SetFloat("Gain", 0.9f);
    using var effectPipeline = cache.CreateScrollPipeline(Igdrasil.AssetManager, "Effects/SSRLow", context, compiler);
    var effect = new ScenePostEffect(effectPipeline); // Caller owns pipeline; adding to a camera controls effect order.
    using var previous = context.CreateRenderTarget(new(8, 8));
    using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No frame."))
    {
        first.Execute(frame, 8, 8);
        second.Execute(frame, 8, 8);
        frame.BeginPass(previous); frame.EndPass();
        effect.Pipeline.ExecuteWithTargets(frame, 8, 8, new Dictionary<string, ForgeRenderTarget> { ["Previous"] = previous });
        frame.Present();
    }
    Console.WriteLine($"Independent GPU instances: {first.ReadColorRgba8("Image")[0]}, {second.ReadColorRgba8("Image")[0]}");
}
Igdrasil.AssetManager.Clear();
