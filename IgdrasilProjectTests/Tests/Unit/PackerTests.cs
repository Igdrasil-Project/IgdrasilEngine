using System.Runtime.InteropServices;
using IgdrasilEngine.Editor.Build;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class PackerTests
{
    private string _directory = null!;

    [SetUp]
    public void CreateWorkingDirectory()
    {
        _directory = Path.Combine(TestContext.CurrentContext.WorkDirectory,"rune-packer-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void RemoveWorkingDirectory() => Directory.Delete(_directory,true);

    private static string AssetPath(string name) => Path.Combine(TestContext.CurrentContext.TestDirectory,"Assets",name);

    [Test]
    public void TestShaderAsset()
    {
        var shader = new RuneShaderDefinition(AssetPath("test.shader"));
        var path = Path.Combine(_directory,"test.rune");
        shader.Save(path);
        Assert.That(new RuneShaderDefinition(path),Is.EqualTo(shader));
    }

    [Test]
    public void TestShaderDslAssetWithBindingsRoundTrip()
    {
        var shader = new RuneShaderDefinition(AssetPath("new_test.shader"));
        var path = Path.Combine(_directory,"mapped.rune"); shader.Save(path);
        var result = new RuneShaderDefinition(path);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result,Is.EqualTo(shader));
            Assert.That(result.Properties.Select(property => property.Name),Is.EqualTo(new[] { "Tint","MainTex" }));
            Assert.That(result.Bindings.Select(binding => $"{binding.SourceKind}:{binding.SourceName}->{binding.TargetName}"),
                Is.EqualTo(new[] { "Property:Tint->color","Property:MainTex->tex","Engine:Projection->projection" }));
        }
    }

    [Test]
    public void LegacyXmlMustNotBeSilentlyTreatedAsRune()
    {
        Assert.Throws<FormatException>((Action)(() => new RuneShaderDefinition(AssetPath("deprecated.shader.xml"))));
        var shader = new RuneShaderDefinition(AssetPath("test.shader"));
        Assert.That(shader.Passes.Single().Stages.Select(stage => stage.Type),
            Is.EqualTo(new[] { ShaderType.VertexShader,ShaderType.FragmentShader }));
        Assert.That(shader.Passes.Single().Stages.All(stage => stage.Language == ShaderSourceLanguage.Rune && stage.EntryPoint == "main"),Is.True);
    }

    [Test]
    public void MaterialParametersUseRuneDefaultsAndKeepExplicitOverrides()
    {
        var shader = new RuneShaderDefinition(AssetPath("test.shader"));
        using var parameters = new ForgeParameters(shader.Properties);
        var defaults = MemoryMarshal.Read<FVector4>(parameters.Data);
        Assert.That(new[] { defaults.X,defaults.Y,defaults.Z,defaults.W },Is.EqualTo(new[] { .2f,.4f,.6f,1 }).Within(.000001f));
        parameters.SetVector("Tint",new FVector4(1,0,0,1));
        parameters.LoadTextures(_ => throw new AssertionException("White defaults must not load an external asset."));
        using (Assert.EnterMultipleScope())
        {
            var tint = MemoryMarshal.Read<FVector4>(parameters.Data);
            Assert.That(new[] { tint.X,tint.Y,tint.Z,tint.W },Is.EqualTo(new[] { 1f,0,0,1 }));
            Assert.That(shader.Properties.Single(property => property.Name == "MainTex").CreateDefaultValue(),Is.EqualTo("white"));
            Assert.That(parameters.Layout.Properties.Select(property => property.Name),Is.EqualTo(new[] { "Tint","MainTex" }));
        }
    }

    [Test]
    public void TestPacking()
    {
        var assets = Path.Combine(_directory,"Assets"); Directory.CreateDirectory(assets);
        foreach (var name in new[] { "test.shader","new_test.shader" }) File.Copy(AssetPath(name),Path.Combine(assets,name));
        var path = new ProjectAssetPackager().Pack(new AssetPackRequest
        { AssetDirectory = assets, OutputDirectory = _directory, RootBundleName = "shaders.bin" });
        var bundle = new AssetBundleBinarySerializer().Deserialize(File.ReadAllBytes(path))!;
        var shaders = bundle.Guids.Select(id => bundle.Deserialize(id)).OfType<RuneShaderDefinition>().ToArray();
        Assert.That(shaders.Select(shader => shader.Name),Is.EquivalentTo(new[] { "test","Mapped/Unlit" }));
        foreach (var shader in shaders)
        {
            var original = new RuneShaderDefinition(AssetPath(shader.Name == "test" ? "test.shader" : "new_test.shader"));
            Assert.That(shader,Is.EqualTo(original),"Packing must preserve editable stages, Properties and Bindings.");
        }
    }
    [Test]
    public void PackingPreservesNamedAttachmentsOptionalRoutesSamplersAndColorOperations()
    {
        var assets = Path.Combine(_directory,"AttachmentAssets"); Directory.CreateDirectory(assets);
        var original = RuneShaderDefinition.Parse(ForgeAttachmentTests.Source);
        File.WriteAllText(Path.Combine(assets,"attachments.rune"),original.ToString());
        var path = new ProjectAssetPackager().Pack(new AssetPackRequest
        { AssetDirectory=assets,OutputDirectory=_directory,RootBundleName="attachments.bin" });
        var bundle = new AssetBundleBinarySerializer().Deserialize(File.ReadAllBytes(path))!;
        var shader = bundle.Guids.Select(id=>bundle.Deserialize(id)).OfType<RuneShaderDefinition>().Single();
        Assert.That(shader,Is.EqualTo(original));
        Assert.That(shader.RenderTargets[0].GetColorIndex("Normal"),Is.EqualTo(1));
        Assert.That(new ForgeRenderPipelinePlan(shader).Passes.Count,Is.EqualTo(1));
    }

    // [Test]
    // public void PackingPreservesPropertyAttributeMetadataAndSourceSpans()
    // {
    //     var assets=Path.Combine(_directory,"AttributeAssets"); Directory.CreateDirectory(assets);
    //     var source=RunePropertyAttributeTests.Shader("[Range(0,1)] [DisplayName(\"Factor\")] [Tooltip(\"Surface factor\")]\nFloat Value=0.5\n[Enum(\"Opaque\",\"Transparent\")] Int Mode=0");
    //     var original=RuneShaderDefinition.Parse(source);
    //     File.WriteAllText(Path.Combine(assets,"attributes.rune"),source);
    //     var path=new ProjectAssetPackager().Pack(new AssetPackRequest {AssetDirectory=assets,OutputDirectory=_directory,RootBundleName="attributes.bin"});
    //     var bundle=new AssetBundleBinarySerializer().Deserialize(File.ReadAllBytes(path))!;
    //     var loaded=bundle.Guids.Select(id=>bundle.Deserialize(id)).OfType<RuneShaderDefinition>().Single();
    //     Assert.That(loaded,Is.EqualTo(original));
    //     Assert.That(loaded.Properties[0].Metadata.DisplayName,Is.EqualTo("Factor"));
    //     Assert.That(loaded.Properties[1].Metadata.ResolveEnum("Transparent"),Is.EqualTo(1));
    //     Assert.That(loaded.Properties[0].Attributes[0].Arguments[1].Column,Is.EqualTo(original.Properties[0].Attributes[0].Arguments[1].Column));
    // }

}
