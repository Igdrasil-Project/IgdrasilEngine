using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;
using IgdrasilProjectTests.Tests.Integration;
using IgdrasilEngine.Editor.Tools;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ForgePropertiesTests
{
    [Test]
    public void CompilationAndBinaryBundlesPreserveAttributesWithoutChangingGpuLayout()
    {
        var source=ForgePropertiesScenario.Source.Replace("Float Gain = 0.5","[Range(0,1)] [Tooltip(\"Material gain\")]\nFloat Gain = 0.5")
            .Replace("Int Mode = -7","[Enum(\"Negative\" = -7,\"Positive\" = 4)] Int Mode = -7");
        var directory=Path.Combine(TestContext.CurrentContext.WorkDirectory,"attribute-compile-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path=Path.Combine(directory,"attributes.rune"); File.WriteAllText(path,source);
            var backend=new RecordingSpirVCompiler();
            var compiled=VulkanShaderAssetPrecompiler.Compile(path,new ShaderCompilerLibrary([backend]));
            var original=RuneShaderDefinition.Parse(source);
            Assert.That(compiled.Properties,Is.EqualTo(original.Properties));
            var bundle=new AssetBundle(); var id=Guid.NewGuid(); bundle.Serialize(id,compiled);
            var serializer=new AssetBundleBinarySerializer();
            var restored=(SpirVShaderDefinition)serializer.Deserialize(serializer.Serialize(bundle))!.Deserialize(id);
            Assert.That(restored.Properties,Is.EqualTo(original.Properties));
            Assert.That(restored.Properties[0].Metadata.Tooltip,Is.EqualTo("Material gain"));
            Assert.That(restored.Properties[0].Attributes[0].Arguments[1].Line,Is.EqualTo(original.Properties[0].Attributes[0].Arguments[1].Line));
            Assert.That(new ForgeParameterLayout(restored.Properties).ByteSize,Is.EqualTo(new ForgeParameterLayout(RuneShaderDefinition.Parse(ForgePropertiesScenario.Source).Properties).ByteSize));
            using var parameters=new ForgeParameters(restored.Properties);
            parameters.SetEnum("Mode","Positive");
            Assert.That(restored.Properties.Single(item=>item.Name=="Mode").Metadata.ResolveEnum("Positive"),Is.EqualTo(4));
            Assert.Throws<ShaderPropertyValidationException>((Action)(()=>parameters.SetFloat("Gain",2)));
            // Serializer can restore data without constructors; material creation still revalidates defaults.
            typeof(ShaderPropertyDefinition).GetProperty(nameof(ShaderPropertyDefinition.DefaultValue))!.SetValue(restored.Properties[0],"2");
            Assert.Throws<ShaderPropertyValidationException>((Action)(()=>new ForgeParameters(restored.Properties)));
        }
        finally {Directory.Delete(directory,true);}
    }
    [Test]
    public void BuilderAndBundlePreservePropertiesAndUseForgeLowering()
    {
        var directory = Path.Combine(TestContext.CurrentContext.WorkDirectory,"properties-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory,"shader.rune"); File.WriteAllText(path,ForgePropertiesScenario.Source);
            var backend = new RecordingSpirVCompiler();
            var compiled = VulkanShaderAssetPrecompiler.Compile(path,new ShaderCompilerLibrary([backend]));
            Assert.That(backend.Requests.All(request => request.UseForgeParameters),Is.True);
            foreach (var request in backend.Requests)
                Assert.That(new RuneSemanticToSlangLowerer().Lower(request).Stage.Code,Does.Contain("RuneMaterialParameters"));
            var bundle = new AssetBundle(); var id = Guid.NewGuid(); bundle.Serialize(id,compiled);
            var serializer = new AssetBundleBinarySerializer();
            var loaded = (SpirVShaderDefinition)serializer.Deserialize(serializer.Serialize(bundle))!.Deserialize(id);
            Assert.That(loaded.Properties,Is.EqualTo(compiled.Properties));
            Assert.That(loaded.Bindings,Is.EqualTo(compiled.Bindings));
            using var defaults = new ForgeParameters(loaded.Properties);
            Assert.That(defaults.Layout.ByteSize,Is.EqualTo(176));
        }
        finally { Directory.Delete(directory,true); }
    }
    [Test]
    public void SchemaDefaultsAndEditableSyntaxRoundTripForEverySupportedType()
    {
        var shader = RuneShaderDefinition.Parse(ForgePropertiesScenario.Source);
        Assert.That(RuneShaderDefinition.Parse(shader.ToEditable(shader.Name!)),Is.EqualTo(shader));
        using var parameters = new ForgeParameters(shader.Properties);
        // Packed numeric layout uses eleven float4 rows, including both M2 rows in one slot.
        Assert.That(parameters.Layout.ByteSize,Is.EqualTo(16 * 11));
        Assert.That(parameters.Layout.TextureCount,Is.EqualTo(2));
        parameters.SetFloat("Gain",.7f); parameters.SetInt("Mode",-4); parameters.SetUInt("Count",17); parameters.SetBool("Enabled",false);
        parameters.SetVector("Pair",new FVector2(1,2)); parameters.SetVector("Triple",new FVector3(1,2,3)); parameters.SetVector("Tint",new FVector4(1,2,3,4));
        parameters.SetMatrix("M2",FMatrix2x2.Identity); parameters.SetMatrix("M3",FMatrix3x3.Identity); parameters.SetMatrix("M4",FMatrix4x4.Identity);
        Assert.That(shader.Properties.Single(p => p.Name == "M2").CreateDefaultValue(),Is.EqualTo(new FMatrix2x2(.1f,.2f,.3f,.4f)));
        parameters.SetTexture("Albedo",null); // Explicit white overrides an unresolved asset default.
    }

    [Test]
    public void ShaderDeclarationsHaveStableSlotsAcrossAllStagesAndAliases()
    {
        var parsed = RuneShaderDefinition.Parse(ForgePropertiesScenario.Source);
        var shader = new RuneShaderDefinition(parsed.Name,parsed.Properties,parsed.Bindings,[parsed.Passes[0]],parsed.RenderTargets);
        var stage = new ShaderStageDefinition(ShaderType.ComputeShader,ShaderSourceLanguage.Rune,"main",null,shader.ToEditable(shader.Name!));
        var request = new ShaderCompilationRequest(new("Vulkan",ShaderArtifactFormat.SpirV),stage) { UseForgeParameters = true };
        var code = new RuneSemanticToSlangLowerer().Lower(request.WithStage(stage)).Stage.Code!;
        Assert.That(code,Does.Contain("vk::binding(3, 0)"));
        Assert.That(code,Does.Contain("Sampler2D Albedo")); Assert.That(code,Does.Contain("vk::binding(5, 0)"));
        Assert.That(code,Does.Contain("float2x2(_RunePropertyData[8].xy, _RunePropertyData[8].zw)"));
        Assert.That(code,Does.Contain("#define uGain Gain"));
        Assert.That(code,Does.Not.Contain("static const float Gain"));
        Assert.That(code,Does.Not.Contain("static const float4 Tint"));
    }

    [TestCase(ShaderPropertyType.Double)]
    [TestCase(ShaderPropertyType.String)]
    public void UnsupportedTypesFailExplicitly(ShaderPropertyType type) =>
        Assert.Throws<NotSupportedException>((Action)(() => new ForgeParameterLayout([new(type,"Value","0")])));

    [TestCase("main")]
    [TestCase("RuneColor")]
    [TestCase("_RunePropertyData")]
    [TestCase("not an identifier")]
    public void InvalidOrReservedNamesFailBeforeCompilation(string name) =>
        Assert.Throws<ArgumentException>((Action)(() => new ForgeParameterLayout([new(ShaderPropertyType.Float,name,"0")])));

    [Test]
    public void SettersRejectUnknownNamesMismatchedTypesNonFiniteValuesAndDisposedCollections()
    {
        using var parameters = new ForgeParameters([new(ShaderPropertyType.Float,"Gain","1"),new(ShaderPropertyType.Vector2,"Pair","(1,2)")]);
        Assert.Throws<KeyNotFoundException>((Action)(() => parameters.SetFloat("gain",1)));
        Assert.Throws<ArgumentException>((Action)(() => parameters.SetInt("Gain",1)));
        Assert.Throws<ArgumentException>((Action)(() => parameters.SetTexture("Gain",null)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => parameters.SetFloat("Gain",float.NaN)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => parameters.SetVector("Pair",new FVector2(1,float.PositiveInfinity))));
        parameters.Dispose();
        Assert.Throws<ObjectDisposedException>((Action)(() => parameters.SetFloat("Gain",1)));
    }

    [Test]
    public void DuplicateNamesAndPortableLimitsAreValidated()
    {
        Assert.Throws<ArgumentException>((Action)(() => new ForgeParameterLayout([new(ShaderPropertyType.Float,"Value","0"),new(ShaderPropertyType.Float,"Value","0")])));
        var textures = Enumerable.Range(0, 17)
            .Select(i => new ShaderPropertyDefinition(ShaderPropertyType.Texture2D, "Tex" + i, "white")).ToArray();
        Assert.That(new ForgeParameterLayout(textures.Take(16)).TextureCount, Is.EqualTo(16));
        Assert.Throws<ArgumentException>((Action)(() => new ForgeParameterLayout(textures)));
        Assert.Throws<ArgumentException>((Action)(() => new ForgeParameterLayout(Enumerable.Range(0,257).Select(i => new ShaderPropertyDefinition(ShaderPropertyType.Matrix4x4,"Mat"+i,"Identity")))));
        Assert.That(new ForgeParameterLayout(Enumerable.Range(0,256).Select(i => new ShaderPropertyDefinition(ShaderPropertyType.Matrix4x4,"Mat"+i,"Identity"))).ByteSize,Is.EqualTo(16384));
    }

    [Test]
    public void MalformedMatrixDefaultsAreRejected()
    {
        Assert.Throws<FormatException>((Action)(() => new ForgeParameters([new(ShaderPropertyType.Matrix3x3,"Transform","(1,2,3)")])));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => new ForgeParameters([new(ShaderPropertyType.Float,"Gain","NaN")])));
    }
}
