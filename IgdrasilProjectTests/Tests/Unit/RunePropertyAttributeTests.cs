using System.Reflection;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Mathematics.Vectors;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Semantics;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RunePropertyAttributeTests
{
    internal static string Shader(string declaration) => "Shader \"Attributes\"\n{\nProperties\n{\n"+declaration+"\n}\nPass \"Main\"\n{\nDraw Fullscreen\nDepthTest Off\nDepthWrite Off\nFragment = \"\"\"\nfloat4 main():SV_Target{return float4(1,1,1,1);}\n\"\"\"\n}\n}";
    private static ShaderPropertyDefinition Property(string declaration) => RuneShaderDefinition.Parse(Shader(declaration)).Properties.Single();

    [Test]
    public void MetadataLocationsDefaultsAndEditableSyntaxRoundTrip()
    {
        var source=Shader("  [Range(0, 1)] [Clamp]\n  [DisplayName(\"Metallic Factor\")]\n  [Tooltip(\"Controls \\\"metal\\\" response.\")]\n  [Group(\"Surface\")] [Step(0.1)] [Hidden] [ReadOnly]\n  Float Metallic=2");
        var shader=RuneShaderDefinition.Parse(source);
        var property=shader.Properties.Single();
        Assert.That(property.Metadata.Minimum,Is.Zero);
        Assert.That(property.Metadata.Maximum,Is.EqualTo(1));
        Assert.That(property.Metadata.DisplayName,Is.EqualTo("Metallic Factor"));
        Assert.That(property.Metadata.Tooltip,Is.EqualTo("Controls \"metal\" response."));
        Assert.That(property.Metadata.Group,Is.EqualTo("Surface"));
        Assert.That(property.Metadata.Hidden && property.Metadata.ReadOnly,Is.True);
        Assert.That(property.CreateDefaultValue(),Is.EqualTo(1f));
        Assert.That(property.Attributes[0].Line,Is.EqualTo(4));
        Assert.That(property.Attributes[0].Column,Is.EqualTo(2));
        Assert.That(property.Attributes[0].Arguments[1].Column,Is.EqualTo(12));
        Assert.That(RuneShaderDefinition.Parse(shader.ToEditable("Attributes")),Is.EqualTo(shader));
        Assert.That(property.Attributes,Is.Not.InstanceOf<ShaderPropertyAttribute[]>());
    }

    [TestCase("[Bogus] Float Value=1")]
    [TestCase("[Range(1)] Float Value=1")]
    [TestCase("[Range(\"low\",1)] Float Value=1")]
    [TestCase("[Range(true,1)] Float Value=1")]
    [TestCase("[Range(2,1)] Float Value=1")]
    [TestCase("[Range(0,1)] [Min(2)] Float Value=1")]
    [TestCase("[Range(0,1)] Float Value=2")]
    [TestCase("[Clamp] Float Value=1")]
    [TestCase("[Finite] [Finite] Float Value=1")]
    [TestCase("[PowerOfTwo] Float Value=4")]
    [TestCase("[Enum(1,2)] Int Value=3")]
    [TestCase("[Enum(1,1)] Int Value=1")]
    [TestCase("[Enum(1.5)] Int Value=1")]
    [TestCase("[Range(0,0)] [NonZero] Float Value=0")]
    [TestCase("[Range(3,3)] [PowerOfTwo] Int Value=3")]
    [TestCase("[Step(0)] Float Value=1")]
    [TestCase("[Range(0,1)] [Logarithmic] Float Value=1")]
    [TestCase("[SRGB] Float Value=1")]
    [TestCase("[SRGB] [Linear] Texture2D Value=\"\"")]
    [TestCase("[SRGB] [NormalMap] Texture2D Value=\"\"")]
    [TestCase("[Color] Float Value=1")]
    [TestCase("[Tooltip(\"\\q\")] Float Value=1")]
    [TestCase("[Range(1e100,1e101)] Float Value=1")]
    [TestCase("[Min(1e-100)] [Max(1)] [Logarithmic] Float Value=0.5")]
    public void InvalidAttributesAndDefaultsHaveActionableDiagnostics(string declaration)
    {
        Assert.Throws<FormatException>((Action)(()=>RuneShaderDefinition.Parse(Shader(declaration))));
        var syntax=RuneSyntaxAnalyzer.Analyze(new("untitled:attributes.rune",Shader(declaration)));
        Assert.That(RuneSemanticAnalyzer.Analyze(syntax).Any(item=>item.Severity==RuneDiagnosticSeverity.Error),Is.True);
    }

    [Test]
    public void RuntimeRejectsAtomicallyAndClampDoesNotBypassEnumOrPowerOfTwo()
    {
        var declarations=new[]{Property("[Range(0,1)] Vector3 Direction=(0.2,0.3,0.4)"),Property("[Min(1)] [Max(8)] [Clamp] [PowerOfTwo] UInt Count=2"),Property("[Range(0,4)] [Clamp] [Enum(1,2,4)] Int Mode=1")};
        using var parameters=new ForgeParameters(declarations);
        var field=typeof(ForgeParameters).GetField("_data",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var before=((byte[])field.GetValue(parameters)!).ToArray();
        Assert.Throws<ShaderPropertyValidationException>((Action)(()=>parameters.SetVector("Direction",new FVector3(.5f,2,.8f))));
        Assert.That((byte[])field.GetValue(parameters)!,Is.EqualTo(before));
        parameters.SetUInt("Count",100);
        var bytes=(byte[])field.GetValue(parameters)!;
        Assert.That(BitConverter.ToUInt32(bytes,16),Is.EqualTo(8));
        Assert.Throws<ShaderPropertyValidationException>((Action)(()=>parameters.SetUInt("Count",3)));
        Assert.Throws<ShaderPropertyValidationException>((Action)(()=>parameters.SetInt("Mode",3)));
        parameters.SetInt("Mode",100);
        Assert.That(BitConverter.ToInt32(bytes,32),Is.EqualTo(4));
    }

    [Test]
    public void TextureMetadataChecksActualFormatsAndMipCounts()
    {
        var srgb=Property("[SRGB] [NoMipmaps] Texture2D Albedo=\"\"").Metadata;
        Assert.DoesNotThrow((Action)(()=>srgb.ValidateTexture(ForgeRenderTargetColorFormat.Rgba8Srgb,1)));
        Assert.Throws<ShaderPropertyValidationException>((Action)(()=>srgb.ValidateTexture(ForgeRenderTargetColorFormat.Rgba8,1)));
        Assert.Throws<ShaderPropertyValidationException>((Action)(()=>srgb.ValidateTexture(ForgeRenderTargetColorFormat.Rgba8Srgb,2)));
        var normal=Property("[NormalMap] Texture2D Normal=\"normal\"").Metadata;
        Assert.Throws<ShaderPropertyValidationException>((Action)(()=>normal.ValidateTexture(ForgeRenderTargetColorFormat.Rgba8Srgb,1)));
        Assert.DoesNotThrow((Action)(()=>normal.ValidateTexture(ForgeRenderTargetColorFormat.Rgba16Float,1)));
    }

    [TestCase("Int")]
    [TestCase("UInt")]
    public void TextualEnumsPreserveLabelsAndResolveAutomaticAndExplicitValues(string type)
    {
        foreach(var (attribute,expected) in new[]{("[Enum(\"Opaque\",\"Masked\",\"Transparent\")]",2d),("[Enum(\"Opaque\" = 0,\"Masked\" = 1,\"Transparent\" = 4)]",4d)})
        {
            var property=Property(attribute+" "+type+" Mode=0");
            Assert.That(property.Metadata.EnumOptions.Select(item=>item.Label),Is.EqualTo(new[]{"Opaque","Masked","Transparent"}));
            Assert.That(property.Metadata.ResolveEnum("Transparent"),Is.EqualTo(expected));
            using var parameters=new ForgeParameters([property]);
            parameters.SetEnum("Mode","Transparent");
            var field=typeof(ForgeParameters).GetField("_data",BindingFlags.NonPublic|BindingFlags.Instance)!;
            var bytes=(byte[])field.GetValue(parameters)!;
            Assert.That(BitConverter.ToUInt32(bytes),Is.EqualTo((uint)expected));
            var before=bytes.ToArray();
            Assert.Throws<ShaderPropertyValidationException>((Action)(()=>parameters.SetEnum("Mode","transparent")));
            Assert.That(bytes,Is.EqualTo(before));
            Assert.Throws<KeyNotFoundException>((Action)(()=>parameters.SetEnum("Unknown","Opaque")));
            var shader=RuneShaderDefinition.Parse(Shader(attribute+" "+type+" Mode=0"));
            Assert.That(RuneShaderDefinition.Parse(shader.ToEditable("Attributes")),Is.EqualTo(shader));
        }
        var extreme=Property(type=="UInt"?"[Enum(\"Maximum\",4294967295)] UInt Mode=4294967295":"[Enum(\"Minimum\",-2147483648)] Int Mode=-2147483648");
        using var extremes=new ForgeParameters([extreme]);
        extremes.SetEnum("Mode",type=="UInt"?"Maximum":"Minimum");
    }

    [TestCase("[Enum(\"A\",\"A\")] Int Mode=0")]
    [TestCase("[Enum(\"A\",0,\"B\",0)] Int Mode=0")]
    [TestCase("[Enum(\"A\",0,\"B\")] Int Mode=0")]
    [TestCase("[Enum(0,\"A\")] Int Mode=0")]
    [TestCase("[Enum(true,false)] Int Mode=0")]
    [TestCase("[Enum(\" \",0)] Int Mode=0")]
    [TestCase("[Enum(\"A\",1.5)] Int Mode=1")]
    [TestCase("[Enum(\"A\",-1)] UInt Mode=0")]
    [TestCase("[Enum(\"A\",4294967296)] UInt Mode=0")]
    [TestCase("[Enum(\"A\",2147483648)] Int Mode=0")]
    [TestCase("[Enum(\"A\",\"B\")] Float Mode=0")]
    [TestCase("[Enum(\"A\",0,\"B\",4)] [Max(2)] Int Mode=0")]
    [TestCase("[Enum(\"A\",1,\"B\",3)] [PowerOfTwo] Int Mode=1")]
    [TestCase("[Enum(\"A\",1,\"B\",4)] Int Mode=2")]
    public void InvalidTextualEnumsAreRejectedBeforeMaterialCreation(string declaration)
    {
        Assert.Throws<FormatException>((Action)(()=>Property(declaration)));
        var syntax=RuneSyntaxAnalyzer.Analyze(new("untitled:enum.rune",Shader(declaration)));
        Assert.That(syntax.Diagnostics.Any(item=>item.Severity==RuneDiagnosticSeverity.Error),Is.True);
    }

    [Test]
    public void NumericEnumsRemainCompatibleAndEnumHintsExposeLabels()
    {
        var numeric=Property("[Enum(0.1,0.2)] Float Weight=0.1");
        using var parameters=new ForgeParameters([numeric]);
        parameters.SetFloat("Weight",.2f);
        Assert.That(numeric.Metadata.EnumOptions,Is.Empty);
        Assert.Throws<ShaderPropertyValidationException>((Action)(()=>parameters.SetEnum("Weight","0.1")));
        var text=Shader("[Enum(\"Opaque\",0,\"Transparent\",4)] Int Mode=0");
        var syntax=RuneSyntaxAnalyzer.Analyze(new("untitled:enum.rune",text));
        var position=syntax.Source.Position(text.IndexOf("Mode=0",StringComparison.Ordinal)+5);
        var choices=RuneEditorFeatures.Complete(syntax,position);
        Assert.That(choices.Single(item=>item.Label=="4").Detail,Is.EqualTo("Transparent"));
        var help=RuneEditorFeatures.SignatureHelp(syntax,syntax.Source.Position(text.IndexOf("\"Opaque\",",StringComparison.Ordinal)+"\"Opaque\",".Length));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(help),Does.Contain("Label"));
    }

    [Test]
    public void AssignedEnumValuesMatchTheRequestedStepsExampleAndPreserveSourceSpans()
    {
        const string attribute="[Enum(\"Low\" = 16, \"Medium\" = 64, \"High\" = 128, \"Ultra\" = 256)]";
        var source=Shader(attribute+"\nInt Steps = 64");
        var shader=RuneShaderDefinition.Parse(source);
        var property=shader.Properties.Single();
        Assert.That(property.Metadata.EnumValues,Is.EqualTo(new[]{16d,64d,128d,256d}));
        Assert.That(property.Attributes[0].ToString(),Is.EqualTo(attribute));
        Assert.That(property.Attributes[0].Arguments[5].Column,Is.EqualTo(attribute.IndexOf("128",StringComparison.Ordinal)));
        using var parameters=new ForgeParameters(shader.Properties);
        parameters.SetEnum("Steps","High");
        Assert.That(property.Metadata.ResolveEnum("Ultra"),Is.EqualTo(256));
        Assert.That(RuneShaderDefinition.Parse(shader.ToEditable("Attributes")),Is.EqualTo(shader));
        var legacy=Property("[Enum(\"Low\",16,\"High\",128)] Int Steps=16");
        Assert.That(legacy.Attributes[0].ToString(),Is.EqualTo("[Enum(\"Low\" = 16, \"High\" = 128)]"));
    }

    [TestCase("[Enum(\"A\" =)] Int Mode=0")]
    [TestCase("[Enum(\"A\" = true)] Int Mode=0")]
    [TestCase("[Enum(\"A\" = \"B\")] Int Mode=0")]
    [TestCase("[Enum(1 = 2)] Int Mode=0")]
    [TestCase("[Enum(\"A\" = 1 = 2)] Int Mode=0")]
    [TestCase("[Enum(\"A\" = 1, \"B\")] Int Mode=1")]
    [TestCase("[Range(\"A\" = 1)] Int Mode=0")]
    public void InvalidAssignedEnumSyntaxIsRejected(string declaration) =>
        Assert.Throws<FormatException>((Action)(()=>Property(declaration)));

    [Test]
    public void AssignedEnumHintsSuggestNumbersAndSelectTheAssignedSignature()
    {
        var text=Shader("[Enum(\"Low\" = 16, \"High\" = 128)] Int Steps=16");
        var syntax=RuneSyntaxAnalyzer.Analyze(new("untitled:assigned-enum.rune",text));
        var position=syntax.Source.Position(text.IndexOf("= 16",StringComparison.Ordinal)+2);
        var items=RuneEditorFeatures.Complete(syntax,position);
        Assert.That(items.Select(item=>item.Label),Does.Contain("0"));
        Assert.That(items.Select(item=>item.Label),Does.Not.Contain("\"Label\""));
        var help=System.Text.Json.JsonSerializer.SerializeToElement(RuneEditorFeatures.SignatureHelp(syntax,position));
        Assert.That(help.GetProperty("activeSignature").GetInt32(),Is.EqualTo(2));
        Assert.That(help.GetProperty("signatures")[2].GetProperty("label").GetString(),Is.EqualTo("Enum(\"Label\" = value, ...)"));
        var quoted=Property("[Enum(\"A=B\",\"C\")] Int Mode=0");
        Assert.That(quoted.Metadata.ResolveEnum("A=B"),Is.Zero);
    }

    [Test]
    public void AttributeCompletionIsTypeAwareAndSignaturesUseRegistry()
    {
        foreach(var type in new[]{"Float","Texture2D"})
        {
            var source=Shader("[\n"+type+" Value="+(type=="Float"?"1":"\"\"")+"\n");
            var syntax=RuneSyntaxAnalyzer.Analyze(new("untitled:attributes.rune",source));
            var position=syntax.Source.Position(source.IndexOf("[\n",StringComparison.Ordinal)+1);
            var items=RuneEditorFeatures.Complete(syntax,position).Select(item=>item.Label).ToArray();
            Assert.That(items,Does.Contain(type=="Float"?"Range":"SRGB"));
            Assert.That(items,Does.Not.Contain(type=="Float"?"SRGB":"Range"));
        }
        var text=Shader("[Range(0,1)] Float Value=1");
        var parsed=RuneSyntaxAnalyzer.Analyze(new("untitled:attributes.rune",text));
        var help=RuneEditorFeatures.SignatureHelp(parsed,parsed.Source.Position(text.IndexOf("0,1",StringComparison.Ordinal)+2));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(help),Does.Contain("Range(min, max)"));
    }
}
