using IgdrasilEngine.Engine.Bifrost.Scroll;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ScrollTests
{
    private static RuneShaderDefinition Shader(string properties) => RuneShaderDefinition.Parse("Shader \"ScrollTest\"\n{\nProperties\n{\n" + properties + "\n}\nPass \"Main\"\n{\nDraw Fullscreen\nDepthTest Off\nDepthWrite Off\nFragment = \"\"\"\nfloat4 main():SV_Target{return float4(1,1,1,1);}\n\"\"\"\n}\n}");
    private static ScrollAsset Asset(string parameters = "", string fields = "type: Pipeline\nshader: Shaders/Test") => new("version: 1\nname: Test\n" + fields + "\nparameters:\n" + (parameters.Length == 0 ? "  {}" : parameters), "test.scroll");
    private static ResolvedScroll Resolve(string properties, string parameters = "")
    {
        var assets = new Dictionary<string, object> { ["Shaders/Test"] = Shader(properties), ["Test"] = Asset(parameters) };
        return new ScrollResolver(key => assets.GetValueOrDefault(key), (_, _) => { }).Resolve("Test");
    }

    [Test]
    public void ParsePreservesNamesLocationsAndLocalValues()
    {
        var document = Asset("  Tint: [1, 0.5, 0.25, 1]\n  Map: white").Parse();
        Assert.That(document.Name, Is.EqualTo("Test"));
        Assert.That(document.ParameterOverrides["Tint"].Sequence, Is.EqualTo(new[] {"1", "0.5", "0.25", "1"}));
        Assert.That(document.ParameterOverrides["Map"].NameLocation.Line, Is.EqualTo(6));
        Assert.That(document.ParameterOverrides["Map"].NameLocation.Column, Is.EqualTo(2));
    }

    [TestCase("Float Value = 0.5", "0.75", typeof(float))]
    [TestCase("Double Value = 0.5", "0.75", typeof(double))]
    [TestCase("Int Value = 0", "-12", typeof(int))]
    [TestCase("UInt Value = 0", "4294967295", typeof(uint))]
    [TestCase("Bool Value = false", "true", typeof(bool))]
    [TestCase("String Value = \"a\"", "hello", typeof(string))]
    [TestCase("Texture2D Value = \"white\"", "Textures/Test", typeof(string))]
    [TestCase("UIntTexture2D Value = \"IDs\"", "Textures/IDs", typeof(string))]
    public void DecodesAccordingToRuneType(string declaration, string value, Type expected)
    { Assert.That(Resolve(declaration, "  Value: " + value).EffectiveParameters["Value"].Value.GetType(), Is.EqualTo(expected)); }

    [TestCase("Vector2", "[1, 2]", "(1, 2)")]
    [TestCase("Vector3", "[1, 2, 3]", "(1, 2, 3)")]
    [TestCase("Vector4", "[1, 2, 3, 4]", "(1, 2, 3, 4)")]
    [TestCase("Matrix2x2", "[1, 2, 3, 4]", "(1, 2, 3, 4)")]
    [TestCase("Matrix3x3", "[1, 0, 0, 0, 1, 0, 0, 0, 1]", "(1, 0, 0, 0, 1, 0, 0, 0, 1)")]
    [TestCase("Matrix4x4", "[1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]", "(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1)")]
    public void SequencesAndRuneTuplesAgree(string type, string sequence, string tuple)
    {
        var declaration = type + " Value = " + tuple;
        var left = Resolve(declaration, "  Value: " + sequence).EffectiveParameters["Value"].Value;
        var right = Resolve(declaration, "  Value: " + tuple).EffectiveParameters["Value"].Value;
        Assert.That(left.GetType(), Is.EqualTo(right.GetType()));
        Assert.That(ShaderPropertyDefinition.FormatValue(left), Is.EqualTo(ShaderPropertyDefinition.FormatValue(right)));
    }

    [Test]
    public void DefaultsClampAndExplicitEnumReuseRuneMetadata()
    {
        var result = Resolve("[Range(0, 1)] [Clamp] Float Strength = 0.5\n[Enum(\"Low\" = 16, \"High\" = 128)] Int Mode = 16\nVector2 Size = (1, 2)", "  Strength: 2\n  Mode: High");
        Assert.That(result.EffectiveParameters["Strength"].Value, Is.EqualTo(1f));
        Assert.That(result.EffectiveParameters["Mode"].Value, Is.EqualTo(128));
        Assert.That(result.EffectiveParameters["Size"].Value, Is.EqualTo(new FVector2(1, 2)));
        Assert.That(result.EffectiveParameters["Size"].SourceAsset, Is.Null);
    }

    [TestCase("[Enum(\"X\", \"Y\", \"Z\", \"W\")] Int Value = 0", "W", "3")]
    [TestCase("[Enum(\"Low\" = 16, \"High\" = 128)] Int Value = 16", "High", "128")]
    public void NumericAndLabelEnumsAgree(string declaration, string label, string number) =>
        Assert.That(Resolve(declaration, "  Value: " + label).EffectiveParameters["Value"].Value, Is.EqualTo(Resolve(declaration, "  Value: " + number).EffectiveParameters["Value"].Value));

    [TestCase("Float Value = 0", "wrong")]
    [TestCase("Bool Value = true", "1")]
    [TestCase("UInt Value = 0", "-1")]
    [TestCase("Int Value = 0", "0.5")]
    [TestCase("Vector2 Value = (0,0)", "[1,2,3]")]
    [TestCase("Vector2 Value = (0,0)", "[1]")]
    [TestCase("[Range(0,1)] Float Value = 0", "2")]
    [TestCase("[Enum(\"Low\",\"High\")] Int Value = 0", "Ultra")]
    [TestCase("[Enum(\"Low\",\"High\")] Int Value = 0", "16")]
    public void RejectsInvalidTypedOverrides(string declaration, string raw) => Assert.Throws<ScrollException>((Action)(() => Resolve(declaration, "  Value: " + raw)));

    [TestCase("version: 2\nname: Test\ntype: Pipeline\nshader: Test", "SCROLL1005")]
    [TestCase("version: 1\nname: Test\ntype: Pipeline", "SCROLL1004")]
    [TestCase("version: 1\nname: Test\nparent: Base\ninvalid: 5", "SCROLL1002")]
    [TestCase("version: 1\nname: Test\nparent: Base\nparameters: {X: 1, X: 2}", "SCROLL1000")]
    [TestCase("[broken", "SCROLL1000")]
    public void SchemaErrorsAreStructured(string source, string code)
    { var error = Assert.Throws<ScrollException>((Action)(() => ScrollSerializer.Parse(source, "bad.scroll"))); Assert.That(error!.Diagnostics[0].Code, Is.EqualTo(code)); }

    [Test]
    public void UnknownPropertyIncludesContextAndExactRange()
    {
        var error = Assert.Throws<ScrollException>((Action)(() => Resolve("Float Strength = 0", "  Strengt: 1")));
        Assert.That(error!.Diagnostics[0].Message, Does.Contain("Shaders/Test").And.Contain("Strength").And.Contain("Strengt"));
        Assert.That(error.Diagnostics[0].Location.Line, Is.EqualTo(5));
    }

    [Test]
    public void ThreeLevelInheritancePreservesProvenanceAndLocalSerialization()
    {
        var assets = new Dictionary<string, object> { ["Shaders/Test"] = Shader("Float A = 0\nFloat B = 0"), ["Root"] = Asset("  A: 1"), ["Middle"] = Asset("  B: 2", "parent: Root"), ["Child"] = Asset("  A: 3", "parent: Middle") };
        var resolver = new ScrollResolver(key => assets.GetValueOrDefault(key), (_, _) => { });
        var child = resolver.Resolve("Child");
        Assert.That(child.EffectiveParameters["A"].Value, Is.EqualTo(3f));
        Assert.That(child.EffectiveParameters["B"].Value, Is.EqualTo(2f));
        Assert.That(child.EffectiveParameters["B"].SourceAsset, Is.EqualTo("Middle"));
        Assert.That(child.EffectiveParameters["B"].IsInherited, Is.True);
        Assert.That(resolver.Resolve("Root").EffectiveParameters["A"].Value, Is.EqualTo(1f));
        var saved = ScrollSerializer.Parse(ScrollSerializer.Write(child.Document));
        Assert.That(saved.ParameterOverrides.Keys, Is.EqualTo(new[] {"A"}));
        Assert.That(child.Dependencies, Is.EquivalentTo(new[] {"Root", "Middle", "Shaders/Test"}));
    }

    [TestCase("A", "B")]
    [TestCase("A", "A")]
    public void CyclesFailWithoutRecursionOverflow(string name, string parent)
    {
        var assets = new Dictionary<string, object> { ["A"] = Asset("", "parent: " + parent), ["B"] = Asset("", "parent: " + name) };
        var error = Assert.Throws<ScrollException>((Action)(() => new ScrollResolver(key => assets.GetValueOrDefault(key), (_, _) => { }).Resolve(name)));
        Assert.That(error!.Message, Does.Contain("cycle").And.Contain("A"));
    }

    [Test]
    public void SerializerPreservesEnumLabelAndNormalizesVector()
    {
        var original = Asset("  Tint: (1, 0.5, 0.25, 1)\n  Mode: High").Parse();
        var saved = ScrollSerializer.Write(original);
        Assert.That(saved, Does.Contain("(1, 0.5, 0.25, 1)"));
        var result = ScrollSerializer.Parse(saved);
        Assert.That(result.ParameterOverrides["Mode"].Scalar, Is.EqualTo("High"));
        Assert.That(ScrollSerializer.Write(result), Is.EqualTo(saved));
    }

    [Test]
    public void QuotedNumericEnumLabelsRemainDistinctFromNumericIdsAcrossSerialization()
    {
        const string declaration = "[Enum(\"16\" = 128, \"Low\" = 16)] Int Mode = 16";
        Assert.That(Resolve(declaration, "  Mode: 16").EffectiveParameters["Mode"].Value, Is.EqualTo(16));
        Assert.That(Resolve(declaration, "  Mode: \"16\"").EffectiveParameters["Mode"].Value, Is.EqualTo(128));
        var saved = ScrollSerializer.Parse(ScrollSerializer.Write(Asset("  Mode: \"16\"").Parse()));
        Assert.That(saved.ParameterOverrides["Mode"].IsQuoted, Is.True);
    }

    [TestCase("null")]
    [TestCase("~")]
    [TestCase("!!int 4")]
    [TestCase("{nested: 4}")]
    [TestCase("&value 4")]
    public void UnsafeOrUnsupportedYamlValuesHaveOriginalSourceDiagnostics(string literal)
    {
        var error = Assert.Throws<ScrollException>((Action)(() => Asset("  Value: " + literal)));
        Assert.That(error!.Diagnostics[0].Location.Document, Is.EqualTo("test.scroll"));
        Assert.That(error.Diagnostics[0].Location.Line, Is.EqualTo(5));
    }

    [Test]
    public void SerializerDoesNotTurnScalarStringIntoASequence()
    {
        var document = ScrollSerializer.Parse(ScrollSerializer.Write(Asset("  Value: \"(1,2)\"").Parse()));
        Assert.That(document.ParameterOverrides["Value"].Scalar, Is.EqualTo("(1,2)"));
        Assert.That(document.ParameterOverrides["Value"].Sequence, Is.Null);
    }
}

