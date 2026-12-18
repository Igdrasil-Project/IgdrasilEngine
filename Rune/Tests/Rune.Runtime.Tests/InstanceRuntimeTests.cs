using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class InstanceRuntimeTests
{
    private static ShaderPropertyDefinition P(ShaderPropertyType type, string name, string value) => new(type, name, value);
    private static ForgeRuneInstanceLayout Layout(params ShaderPropertyDefinition[] properties) => new(new RuneInstanceSchema("Test/Medium", 7, properties));
    private static uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);

    [Test]
    public void ScalarRecordHasExpectedHeaderAndBitPatterns()
    {
        var layout = Layout(P(ShaderPropertyType.Bool,"Enabled","true"), P(ShaderPropertyType.Int,"Bias","-2"), P(ShaderPropertyType.UInt,"Index","4294967295"), P(ShaderPropertyType.Float,"Density","0.25"));
        using var parameters = new ForgeParameters(layout.Schema.Properties);
        var words = new uint[layout.WordCount];
        layout.Write(parameters, words);
        Assert.That(words, Is.EqualTo(new uint[] {0x52494E53,7,20,0, 1,0,0,0, unchecked((uint)-2),0,0,0, uint.MaxValue,0,0,0, Bits(.25f),0,0,0}));
    }

    [TestCase(ShaderPropertyType.Vector2, "(1,2)", 2)]
    [TestCase(ShaderPropertyType.Vector3, "(1,2,3)", 3)]
    [TestCase(ShaderPropertyType.Vector4, "(1,2,3,4)", 4)]
    public void VectorRecordUsesOneAlignedSlot(ShaderPropertyType type, string literal, int count)
    {
        var layout = Layout(P(type,"Value",literal));
        using var parameters = new ForgeParameters(layout.Schema.Properties);
        var words = new uint[layout.WordCount];
        layout.Write(parameters,words);
        Assert.That(words.Length, Is.EqualTo(8));
        Assert.That(words[4..], Is.EqualTo(Enumerable.Range(0,4).Select(i => i < count ? Bits(i+1) : 0u).ToArray()));
    }

    [TestCase(ShaderPropertyType.Matrix2x2, 2)]
    [TestCase(ShaderPropertyType.Matrix3x3, 3)]
    [TestCase(ShaderPropertyType.Matrix4x4, 4)]
    public void MatrixRowsHaveSixteenByteStride(ShaderPropertyType type, int size)
    {
        var layout = Layout(P(type,"Transform","Identity"));
        using var parameters = new ForgeParameters(layout.Schema.Properties);
        var words = new uint[layout.WordCount];
        layout.Write(parameters,words);
        Assert.That(words.Length, Is.EqualTo(4+size*4));
        for (var row=0; row<size; row++)
            for (var column=0; column<4; column++)
                Assert.That(words[4+row*4+column], Is.EqualTo(Bits(row==column ? 1f : 0f)));
    }

    [Test]
    public void MatrixUpdatePreservesRowOrderAndTypedReadback()
    {
        var property = P(ShaderPropertyType.Matrix2x2,"Transform","Identity");
        var layout = Layout(property);
        using var parameters = new ForgeParameters(layout.Schema.Properties);
        var matrix = new FMatrix2x2(1f,2f,3f,4f);
        parameters.SetMatrix("Transform",matrix);
        var words = new uint[layout.WordCount];
        layout.Write(parameters,words);
        Assert.That(words[4..], Is.EqualTo(new uint[]{Bits(1),Bits(2),0,0,Bits(3),Bits(4),0,0}));
        Assert.That(layout.Get(parameters,property), Is.EqualTo(matrix));
    }

    [Test]
    public void SeparateParameterCollectionsDoNotShareValues()
    {
        var property = P(ShaderPropertyType.Float,"Density","0.25");
        var layout = Layout(property);
        using var first = new ForgeParameters(layout.Schema.Properties);
        using var second = new ForgeParameters(layout.Schema.Properties);
        first.SetFloat("Density",.75f);
        Assert.That(layout.Get(first,property), Is.EqualTo(.75f));
        Assert.That(layout.Get(second,property), Is.EqualTo(.25f));
        Assert.Throws<ArgumentException>((Action)(() => first.SetInt("Density",2)));
        Assert.Throws<KeyNotFoundException>((Action)(() => first.SetFloat("Missing",1)));
        Assert.That(layout.Get(first,property), Is.EqualTo(.75f));
    }

    [Test]
    public void AdjacentRecordsDoNotOverwriteEachOther()
    {
        var a = Layout(P(ShaderPropertyType.Float,"Density","0.25"));
        var b = new ForgeRuneInstanceLayout(new RuneInstanceSchema("Test/Other",8,new[]{P(ShaderPropertyType.Vector4,"Color","(1,2,3,4)")}));
        using var pa = new ForgeParameters(a.Schema.Properties);
        using var pb = new ForgeParameters(b.Schema.Properties);
        var words = new uint[4+a.WordCount+b.WordCount+4];
        a.Write(pa,words.AsSpan(4,a.WordCount));
        b.Write(pb,words.AsSpan(4+a.WordCount,b.WordCount));
        var before = words.ToArray();
        pa.SetFloat("Density",.5f);
        a.Write(pa,words.AsSpan(4,a.WordCount));
        before[8]=Bits(.5f);
        Assert.That(words, Is.EqualTo(before));
        Assert.That(words[4+a.WordCount+1], Is.EqualTo(8u));
    }

    [TestCase(ShaderPropertyType.Texture2D,"\"white\"")]
    [TestCase(ShaderPropertyType.StorageBuffer,"\"\"")]
    public void InstanceSchemasRejectResources(ShaderPropertyType type,string literal)
    {
        Assert.Throws<FormatException>((Action)(() => ForgeRuneInstanceLayout.Validate("Test/Medium",new List<ShaderPropertyDefinition>{P(type,"Resource",literal)})));
    }
}
