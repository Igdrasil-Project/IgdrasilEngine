using System.Buffers.Binary;
using System.Text;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilProjectTests.Tests.Unit;

public partial class CompilationTests
{
    private static ShaderPropertyDefinition P(ShaderPropertyType type, string name, string value) => new(type,name,value);
    private static uint F(float value) => BitConverter.SingleToUInt32Bits(value);
    private static uint[] Words(ForgeParameters p)
    {
        var result = new uint[p.Data.Length / 4];
        for (int i=0;i<result.Length;i++) result[i]=BinaryPrimitives.ReadUInt32LittleEndian(p.Data[(i*4)..]);
        return result;
    }
    [Test]
    public void ScalarSlotLayout()
    {
        using var p = new ForgeParameters(new[] { P(ShaderPropertyType.Bool,"Enabled","true"), P(ShaderPropertyType.Int,"Signed","-7"), P(ShaderPropertyType.UInt,"Unsigned","4294967295"), P(ShaderPropertyType.Float,"Gain","1.5") });
        Assert.That(Words(p), Is.EqualTo(new uint[] {1,0,0,0,unchecked((uint)-7),0,0,0,uint.MaxValue,0,0,0,F(1.5f),0,0,0}));
    }
    [Test]
    public void VectorSlotLayout()
    {
        using var p = new ForgeParameters(new[] { P(ShaderPropertyType.Vector2,"V2","(1,2)"), P(ShaderPropertyType.Vector3,"V3","(3,4,5)"), P(ShaderPropertyType.Vector4,"V4","(6,7,8,9)") });
        Assert.That(Words(p), Is.EqualTo(new float[] {1,2,0,0,3,4,5,0,6,7,8,9}.Select(F).ToArray()));
    }
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    public void MatrixRowLayout(int n)
    {
        var type = n switch {2=>ShaderPropertyType.Matrix2x2,3=>ShaderPropertyType.Matrix3x3,_=>ShaderPropertyType.Matrix4x4};
        using var p = new ForgeParameters(new[] { P(type,"M","("+string.Join(",",Enumerable.Range(1,n*n))+")") });
        var expected = new uint[n*4];
        for(int r=0;r<n;r++) for(int c=0;c<n;c++) expected[r*4+c]=F(r*n+c+1);
        Assert.That(Words(p), Is.EqualTo(expected));
    }
    private static ShaderPropertyDefinition[] Mixed() => new[] { P(ShaderPropertyType.Float,"Gain","2"), P(ShaderPropertyType.Matrix2x2,"Transform","(1,2,3,4)"), P(ShaderPropertyType.Vector3,"Center","(5,6,7)"), P(ShaderPropertyType.Int,"Mode","-2") };
    [Test]
    public void MixedPropertyLayout()
    {
        var l = new ForgeParameterLayout(Mixed());
        Assert.That(l.ByteSize,Is.EqualTo(80));
        Assert.That(l.Find("Gain",ShaderPropertyType.Float).Offset,Is.EqualTo(0));
        Assert.That(l.Find("Transform",ShaderPropertyType.Matrix2x2).Offset,Is.EqualTo(16));
        Assert.That(l.Find("Center",ShaderPropertyType.Vector3).Offset,Is.EqualTo(48));
        Assert.That(l.Find("Mode",ShaderPropertyType.Int).Offset,Is.EqualTo(64));
        var code=l.ToSlang(Array.Empty<ShaderBindingDefinition>());
        Assert.That(code,Does.Contain("float4 _RunePropertyData[5]").And.Contain("float2x2(_RunePropertyData[1].xy,_RunePropertyData[2].xy)").And.Contain("asint(_RunePropertyData[4].x)"));
    }
    [Test]
    public void InstanceRecordHeaderAndPayload()
    {
        var l=new ForgeRuneInstanceLayout(new RuneInstanceSchema("Demo",7,Mixed()));
        using var p=new ForgeParameters(Mixed());
        var record=new uint[l.WordCount];
        l.Write(p,record);
        Assert.That(record,Is.EqualTo(new uint[] {0x52494E53,7,24,0,F(2),0,0,0,F(1),F(2),0,0,F(3),F(4),0,0,F(5),F(6),F(7),0,unchecked((uint)-2),0,0,0}));
        Assert.That(l.Get(p,Mixed()[3]),Is.EqualTo(-2));
    }
    [Test]
    public void InstanceAccessorOffsets()
    {
        var l=new ForgeRuneInstanceLayout(new RuneInstanceSchema("Demo",7,Mixed()));
        var b=new StringBuilder(); l.WriteSlang(b); var code=b.ToString();
        Assert.That(code,Does.Contain("count - index < 24u").And.Contain("InstanceData[index + 1u] != 7u").And.Contain("values.Gain = asfloat(InstanceData[index + 4u])").And.Contain("values.Transform = float2x2(asfloat(InstanceData[index + 8u]), asfloat(InstanceData[index + 9u]), asfloat(InstanceData[index + 12u]), asfloat(InstanceData[index + 13u]))").And.Contain("values.Mode = asint(InstanceData[index + 20u])"));
    }
    [Test]
    public void StableSchemaTags()
    {
        var pass=Fullscreen("Main","float4 main():SV_Target { return 1; }");
        var a=("a.runemodule","Module \"A\" {\nInstanceProperties {\nFloat Gain = 1\n}\n}");
        var b=("b.runemodule","Module \"B\" {\nInstanceProperties {\nFloat Gain = 2\n}\n}");
        foreach(var imports in new[]{"Import \"a.runemodule\"\nImport \"b.runemodule\"\n","Import \"b.runemodule\"\nImport \"a.runemodule\"\n"})
        {
            var d=Definition(imports+pass,a,b);
            Assert.That(d.InstanceSchemas.Select(s=>(s.Module,s.Tag)).ToArray(),Is.EqualTo(new[]{("A",1u),("B",2u)}));
        }
    }
    // Follow the descriptor variable's pointer and block type to its array member.
    private static void AssertBufferStride(byte[] data,uint binding,uint stride)
    {
        uint W(int i)=>BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i*4,4));
        var instructions=new List<uint[]>();
        for(int i=5;i<data.Length/4;){int n=(int)(W(i)>>16); Assert.That(n,Is.GreaterThan(0).And.LessThanOrEqualTo(data.Length/4-i)); instructions.Add(Enumerable.Range(i,n).Select(W).ToArray()); i+=n;}
        IEnumerable<uint[]> Op(uint op)=>instructions.Where(x=>(x[0]&65535)==op);
        var id=Op(71).Single(x=>x.Length==4&&x[2]==33&&x[3]==binding&&Op(71).Any(y=>y.Length==4&&y[1]==x[1]&&y[2]==34&&y[3]==0))[1];
        var pointer=Op(59).Single(x=>x[2]==id)[1];
        var block=Op(32).Single(x=>x[1]==pointer)[3];
        var visited = new HashSet<uint>();

        Assert.That(
            HasArrayStride(block),
            Is.True,
            $"Binding {binding}: expected array stride {stride}"
        );
        return;

        bool HasArrayStride(uint type)
        {
            if (!visited.Add(type))
                return false;

            // OpTypeArray / OpTypeRuntimeArray
            var array = Op(28)
                .Concat(Op(29))
                .FirstOrDefault(x => x[1] == type);

            if (array is not null)
            {
                if (Op(71).Any(x =>
                        x.Length == 4 &&
                        x[1] == type &&
                        x[2] == 6 &&
                        x[3] == stride))
                    return true;

                return HasArrayStride(array[2]);
            }

            // OpTypeStruct
            var structure = Op(30)
                .FirstOrDefault(x => x[1] == type);

            return structure is not null &&
                   structure.Skip(2).Any(HasArrayStride);
        }
    }
    [Test]
    public void MaterialArrayStride()
    {
        var d=Definition("Properties {\nFloat Gain = 2\nVector3 Center = (1,2,3)\n}\n"+Fullscreen("Main","float4 main():SV_Target { return float4(Center,Gain); }"));
        AssertBufferStride(Compile(Compiler(),Request(d,"Main",ShaderType.FragmentShader,true)).Data,3,16);
    }
    [Test]
    public void InstanceArrayStride()
    {
        var d=Definition("Import \"demo.runemodule\"\n"+Fullscreen("Main","float4 main(float4 p:SV_Position):SV_Target { Demo::InstanceProperties v; bool ok=Demo::TryGetInstanceProperties(uint(p.x),v); return float4(v.Center,ok ? v.Density : 0); }"),("demo.runemodule","Module \"Demo\" {\nInstanceProperties {\nFloat Density = 2\nVector3 Center = (0,0,0)\n}\n}"));
        AssertBufferStride(Compile(Compiler(),Request(d,"Main",ShaderType.FragmentShader,true)).Data,15,4);
    }
}
