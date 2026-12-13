using IgdrasilEngine.Editor.Build;
using IgdrasilEngine.Engine;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Scroll;
using IgdrasilEngine.Engine.Bifrost.Primitives.Image;
using IgdrasilEngine.Engine.IO;
using IgdrasilEngine.Engine.IO.Assets;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;
using IgdrasilEngine.Engine.Rendering;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
[NonParallelizable]
public class ScrollPackagingTests
{
    private string _directory = null!;
    [SetUp] public void Setup() { _directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "scroll-pack-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_directory); }
    [TearDown] public void Cleanup() { Igdrasil.AssetManager.Clear(); Directory.Delete(_directory, true); }

    private string CreateAssets(string child = "version: 1\nname: Child\nparent: Parent\nparameters: {Tint: [0.1, 0.2, 0.3, 1]}")
    {
        var assets = Path.Combine(_directory, "Assets"); Directory.CreateDirectory(assets);
        File.Copy(Path.Combine(TestContext.CurrentContext.TestDirectory, "Assets/test.shader"), Path.Combine(assets, "Program.rune"));
        File.WriteAllText(Path.Combine(assets, "Parent.scroll"), "version: 1\nname: DisplayNameDoesNotReplaceIdentity\ntype: Pipeline\nshader: Program\nparameters: {MainTex: Pixel}");
        File.WriteAllText(Path.Combine(assets, "Child.scroll"), child);
        using var stream = File.Create(Path.Combine(assets, "Pixel.png"));
        new RawImage(1, 1, new byte[] {255,255,255,255}).SavePng(stream);
        return assets;
    }

    [Test]
    public void ActualProjectPackageLoadsAfterRemovingAllSources()
    {
        var assets = CreateAssets();
        var output = Path.Combine(_directory, "dist");
        var package = new ProjectAssetPackager().Pack(new AssetPackRequest { AssetDirectory = assets, OutputDirectory = output, RootBundleName = "assets.bin" });
        Directory.Delete(assets, true);
        var bundle = new AssetBundleBinarySerializer().Deserialize(File.ReadAllBytes(package))!;
        var registry = (AssetRegistry)bundle.Deserialize(Guid.Empty)!;
        Assert.That(registry.Items.Select(i => i.AssetPath), Is.EquivalentTo(new[] {"Parent", "Child", "Program", "Pixel"}));
        foreach (var item in registry.Items) Igdrasil.AssetManager.LoadAsset(item.AssetPath, bundle.Deserialize(item.Guid)!);
        var child = Igdrasil.AssetManager.GetScroll("Child");
        Assert.That(child.Dependencies, Is.EquivalentTo(new[] {"Parent", "Program", "Pixel"}));
        Assert.That(child.EffectiveParameters["MainTex"].Value, Is.EqualTo("Pixel"));
        Assert.That(child.Document.Name, Is.EqualTo("Child"));
        Assert.That(Igdrasil.AssetManager.GetScroll("Parent").AssetIdentity, Is.EqualTo("Parent"));
        Assert.That(ShaderValue(child, "Tint"), Is.EqualTo("(0.1, 0.2, 0.3, 1)"));
    }

    [TestCase("version: 1\nname: Child\nparent: Missing", "SCROLL2001")]
    [TestCase("version: 1\nname: Child\nparent: Child", "SCROLL2000")]
    [TestCase("version: 1\nname: Child\nparent: Parent\nparameters: {Missing: 3}", "SCROLL2007")]
    [TestCase("version: 1\nname: Child\nparent: Parent\nparameters: {MainTex: Missing}", "SCROLL2009")]
    [TestCase("version: 1\nname: Child\nparent: Parent\nshader: Other", "SCROLL2004")]
    [TestCase("version: 1\nname: Child\ntype: System.String\nshader: Program", "SCROLL2003")]
    public void ProjectBuildRejectsInvalidScrollBeforeWritingBundles(string child, string expected)
    {
        var assets = CreateAssets(child);
        var error = Assert.Throws<ScrollException>((Action)(() => new ProjectAssetPackager().Pack(new AssetPackRequest { AssetDirectory = assets, OutputDirectory = Path.Combine(_directory, "dist"), RootBundleName = "assets.bin" })));
        Assert.That(error!.Message, Does.Contain(expected));
        Assert.That(error.Diagnostics.Any(d => d.Location.Document.EndsWith("Child.scroll")), Is.True);
        Assert.That(Directory.GetFiles(Path.Combine(_directory, "dist"), "*.bin"), Is.Empty);
    }

    [Test]
    public void NumericApplyCreatesIndependentStateAndRejectsAtomicSchemaMismatch()
    {
        Igdrasil.AssetManager.LoadAsset("Program", IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax.RuneShaderDefinition.Parse(RunePropertyAttributeTests.Shader("Float Value = 1")));
        Igdrasil.AssetManager.LoadAsset("Config", new ScrollAsset("version: 1\nname: Config\ntype: Pipeline\nshader: Program\nparameters: {Value: 2}", "config.scroll"));
        var config = Igdrasil.AssetManager.GetScroll("Config");
        using var first = new ForgeParameters(config.ShaderDefinition.Properties);
        using var second = new ForgeParameters(config.ShaderDefinition.Properties);
        ScrollRuntime.Apply(config, first, (_, _) => throw new AssertionException("Unexpected texture load."));
        ScrollRuntime.Apply(config, second, (_, _) => throw new AssertionException("Unexpected texture load."));
        first.SetFloat("Value", 9);
        Assert.That(System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(second.Data), Is.EqualTo(2f));
        Assert.That(config.EffectiveParameters["Value"].Value, Is.EqualTo(2f));
        using var mismatch = new ForgeParameters([]);
        Assert.Throws<ArgumentException>((Action)(() => ScrollRuntime.Apply(config, mismatch, (_, _) => throw new AssertionException("Unexpected texture load."))));
        Assert.That(mismatch.Version, Is.EqualTo(0));
    }

    private static string ShaderValue(ResolvedScroll scroll, string key) => IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPropertyDefinition.FormatValue(scroll.EffectiveParameters[key].Value);

    [Test]
    public async Task DeferredLoaderRequestsTransitiveDependenciesFromSeparateActualBundles()
    {
        var assets = CreateAssets(); var output = Path.Combine(_directory, "dist");
        var package = new ProjectAssetPackager().Pack(new AssetPackRequest
        {
            AssetDirectory = assets, OutputDirectory = output, RootBundleName = "assets.bin",
            PackingRules = [new() {BundleName = "instances", AssetType = "Scroll"}, new() {BundleName = "programs", AssetType = "Shader"}, new() {BundleName = "images", AssetType = "Image"}]
        });
        var serializer = new AssetBundleBinarySerializer();
        var root = serializer.Deserialize(File.ReadAllBytes(package))!;
        var registry = (AssetRegistry)root.Deserialize(Guid.Empty)!;
        Assert.That(registry.Items.Select(i => i.Bundle).Distinct().Count(), Is.EqualTo(3));
        Directory.Delete(assets, true);
        var manager = new IgdrasilEngine.Engine.Runtime.ForgeAssetManager();
        var loading = manager.LoadScrollAsync("Child");
        var requested = new List<string>();
        while (!loading.IsCompleted)
        {
            var keys = manager.RequestedAssets.ToArray();
            Assert.That(keys, Is.Not.Empty, "Dependency resolution stopped making progress.");
            foreach (var key in keys)
            {
                requested.Add(key);
                var item = registry.Items.Single(i => i.AssetPath == key);
                var bundle = serializer.Deserialize(File.ReadAllBytes(Path.Combine(output, item.Bundle!)))!;
                manager.LoadAsset(key, bundle.Deserialize(item.Guid)!);
            }
        }
        var scroll = await loading;
        Assert.That(requested, Is.EquivalentTo(new[] {"Child", "Parent", "Program", "Pixel"}));
        Assert.That(scroll.EffectiveParameters["MainTex"].Value, Is.EqualTo("Pixel"));
        Assert.That(manager.RequestedAssets, Is.Empty);
    }

    [Test]
    public void BuildDiagnosesDuplicateCanonicalIdentityBeforeWritingOutput()
    {
        var assets = CreateAssets();
        File.WriteAllText(Path.Combine(assets, "Program.scroll"), "version: 1\nname: Conflicting\ntype: Pipeline\nshader: Program");
        var error = Assert.Throws<ScrollException>((Action)(() => new ProjectAssetPackager().Pack(new AssetPackRequest
        {AssetDirectory = assets, OutputDirectory = Path.Combine(_directory, "dist"), RootBundleName = "assets.bin"})));
        Assert.That(error!.Diagnostics[0].Code, Is.EqualTo("SCROLL2010"));
        Assert.That(error.Message, Does.Contain("Program"));
    }
}


