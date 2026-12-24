using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RunePropertyLoweringTests
{
    private static RuneShaderDefinition Definition(string members, params (string Name, string Text)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "RunePropertyLoweringTests", "root.rune");
        var sources = files.ToDictionary(file => Path.Combine(Path.GetDirectoryName(root)!, file.Name), file => file.Text);
        return RuneShaderDefinition.ParseLinked("Shader \"Test\" {\n" + members + "\n}", root, path => sources[path]);
    }

    private static string Code(RuneShaderDefinition definition, bool forge = true)
    {
        var stage = definition.Passes.Single().Stages.Single(item => item.Type == ShaderType.FragmentShader);
        var result = new RuneSemanticToSlangLowerer().Lower(new ShaderCompilationRequest(
            new ShaderCompilationTarget("Vulkan", ShaderArtifactFormat.SpirV), stage)
        {
            RuneDefinition = definition,
            PassName = "Main",
            UseForgeParameters = forge
        });
        return result.Stage.Code!;
    }

    private static string Fragment(string properties, string body, string bindings = "") =>
        "Properties\n{\n" + properties + "\n}\n" + bindings +
        "\nPass \"Main\"\n{\nDraw Fullscreen\nFragment = \"\"\"\n" + body + "\n\"\"\"\n}\n";

    [Test]
    public void StaticAndDynamicMatrixRowsReadBufferDirectly()
    {
        var code = Code(Definition(Fragment(
            "Matrix4x4 LocalToWorld = Identity\nMatrix4x4 WorldToLocal = Identity",
            "uint4 main(float4 p : SV_Position) : SV_Target { uint i = uint(p.x); if (i < 4) return asuint(LocalToWorld[i]); if (i < 8) return asuint(WorldToLocal[i - 4]); if (i == 8) return asuint(LocalToWorld[2].xz); return asuint(WorldToLocal[1][3]); }")));
        Assert.That(code, Does.Contain("asuint(_RunePropertyData[i])"));
        Assert.That(code, Does.Contain("asuint(_RunePropertyData[4 + (i - 4)])"));
        Assert.That(code, Does.Contain("_RunePropertyData[2].xz"));
        Assert.That(code, Does.Contain("_RunePropertyData[5].w"));
        Assert.That(code, Does.Not.Contain("static float4x4 LocalToWorld"));
        Assert.That(code, Does.Not.Contain("static float4x4 WorldToLocal"));
    }

    [Test]
    public void MatrixDimensionsPreserveRowSlotAndComponentOrder()
    {
        var code = Code(Definition(Fragment(
            "Matrix2x2 A = (1, 2, 3, 4)\nMatrix3x3 B = (1, 2, 3, 4, 5, 6, 7, 8, 9)",
            "float4 main() : SV_Target { return float4(A[1][1], B[2][1], A[0][1], B[1][2]); }")));
        Assert.That(code, Does.Contain("_RunePropertyData[1].y"));
        Assert.That(code, Does.Contain("_RunePropertyData[4].y"));
        Assert.That(code, Does.Contain("_RunePropertyData[0].y"));
        Assert.That(code, Does.Contain("_RunePropertyData[3].z"));
        Assert.That(code, Does.Not.Contain("static float2x2 A"));
        Assert.That(code, Does.Not.Contain("static float3x3 B"));
    }

    [Test]
    public void VectorComponentsAndIndexingReadBufferDirectly()
    {
        var code = Code(Definition(Fragment(
            "Vector2 Pair = (1, 2)\nVector3 Triple = (1, 2, 3)\nVector4 Tint = (1, 2, 3, 4)",
            "float4 main(float4 p : SV_Position) : SV_Target { uint i = uint(p.x); return float4(Pair.xy.x + Triple.y, Triple[i], Tint[i], Tint.zw.x); }")));
        Assert.That(code, Does.Contain("_RunePropertyData[0].xy.x"));
        Assert.That(code, Does.Contain("_RunePropertyData[1].y"));
        Assert.That(code, Does.Contain("(_RunePropertyData[1].xyz)[i]"));
        Assert.That(code, Does.Contain("_RunePropertyData[2][i]"));
        Assert.That(code, Does.Contain("_RunePropertyData[2].zw.x"));
        Assert.That(code, Does.Not.Contain("static float2 Pair"));
        Assert.That(code, Does.Not.Contain("static float3 Triple"));
        Assert.That(code, Does.Not.Contain("static float4 Tint"));
    }

    [Test]
    public void WholePropertyUseMaterialisesFullValue()
    {
        var code = Code(Definition(Fragment(
            "Matrix4x4 Transform = Identity\nVector4 Tint = (1, 2, 3, 4)\nFloat Gain = 2",
            "float4 main() : SV_Target { return mul(Transform, Tint) * Gain; }")));
        Assert.That(code, Does.Contain("mul(float4x4(_RunePropertyData[0],_RunePropertyData[1],_RunePropertyData[2],_RunePropertyData[3]), _RunePropertyData[4])"));
        Assert.That(code, Does.Contain("_RunePropertyData[5].x"));
        Assert.That(code, Does.Not.Contain("static float4x4 Transform"));
        Assert.That(code, Does.Not.Contain("static float4 Tint"));
        Assert.That(code, Does.Not.Contain("static float Gain"));
    }

    [Test]
    public void MixedWholeAndElementAccessesShareBufferLayout()
    {
        var code = Code(Definition(Fragment(
            "Matrix4x4 Transform = Identity",
            "float4 main(float4 p : SV_Position) : SV_Target { uint i = uint(p.x); return mul(Transform, float4(1, 2, 3, 4)) + Transform[i]; }")));
        Assert.That(code, Does.Contain("float4x4(_RunePropertyData[0],_RunePropertyData[1],_RunePropertyData[2],_RunePropertyData[3])"));
        Assert.That(code, Does.Contain("_RunePropertyData[i]"));
        Assert.That(code, Does.Not.Contain("static float4x4 Transform"));
    }

    [Test]
    public void NonZeroOffsetsUseDeclaredLayoutSlots()
    {
        var code = Code(Definition(Fragment(
            "Float A = 1\nVector2 B = (1, 2)\nMatrix2x2 C = Identity\nInt D = -1\nUInt E = 1\nBool F = false",
            "float4 main() : SV_Target { return float4(A, B.y, C[1][0] + asfloat(D), float(E) + (F ? 1 : 0)); }")));
        Assert.That(code, Does.Contain("_RunePropertyData[0].x"));
        Assert.That(code, Does.Contain("_RunePropertyData[1].y"));
        Assert.That(code, Does.Contain("_RunePropertyData[3].x"));
        Assert.That(code, Does.Contain("asfloat(asint(_RunePropertyData[4].x))"));
        Assert.That(code, Does.Contain("asuint(_RunePropertyData[5].x)"));
        Assert.That(code, Does.Contain("(asuint(_RunePropertyData[6].x) != 0)"));
    }

    [Test]
    public void AliasesAndBitReinterpretationStaySemanticallyEquivalent()
    {
        var code = Code(Definition(Fragment(
            "Matrix4x4 LocalToWorld = Identity\nUInt VolumeId = 7\nVector4 Tint = (1, 2, 3, 4)",
            "uint4 main(float4 p : SV_Position) : SV_Target { uint i = uint(p.x); return uint4(asuint(M[i]).x, asint(VolumeId), asuint(VolumeId), asuint(color).x); }",
            "Bindings\n{\nProperty LocalToWorld -> M\nProperty Tint -> color\n}")));
        Assert.That(code, Does.Contain("asuint(_RunePropertyData[i])"));
        Assert.That(code, Does.Contain("asint(asuint(_RunePropertyData[4].x))"));
        Assert.That(code, Does.Contain("asuint(asuint(_RunePropertyData[4].x))"));
        Assert.That(code, Does.Contain("asuint(_RunePropertyData[5])"));
        Assert.That(code, Does.Contain("#define M LocalToWorld"));
        Assert.That(code, Does.Not.Contain("static float4x4 LocalToWorld"));
        Assert.That(code, Does.Not.Contain("static uint VolumeId"));
    }

    [Test]
    public void ShadowedPropertyNamesAreNotRewritten()
    {
        var code = Code(Definition(Fragment(
            "Matrix4x4 Transform = Identity",
            "float helper(float Transform) { return Transform * 2; }\nfloat4 main(float4 p : SV_Position) : SV_Target { uint i = uint(p.x); float local = 1; { float Transform = local; local = Transform; } return asuint(Transform[i]) + helper(local); }")));
        Assert.That(code, Does.Contain("return Transform * 2;"));
        Assert.That(code, Does.Contain("local = Transform;"));
        Assert.That(code, Does.Contain("asuint(_RunePropertyData[i])"));
    }

    [Test]
    public void MultipleDeclaratorsShadowPropertyNames()
    {
        var code = Code(Definition(Fragment(
            "Float Gain = 2\nVector2 Offset = (1, 2)",
            "float4 main() : SV_Target { float unused = 0, Gain = 3; float2 a = Offset.xy, Offset = (4, 5); return float4(Gain, Offset.x, a.y, 1); }")));
        Assert.That(code, Does.Contain("float unused = 0, Gain = 3;"));
        Assert.That(code, Does.Contain("float2 a = _RunePropertyData[1].xy, Offset = (4, 5);"));
        Assert.That(code, Does.Contain("return float4(Gain, Offset.x, a.y, 1);"));
    }

    [Test]
    public void LValueWritesFallBackToMaterialisedDeclaration()
    {
        var code = Code(Definition(Fragment(
            "Matrix4x4 Transform = Identity",
            "float4 main() : SV_Target { Transform = float4x4(1); return Transform[0]; }")));
        Assert.That(code, Does.Contain("static float4x4 Transform"));
        Assert.That(code, Does.Contain("Transform = float4x4(1);"));
        Assert.That(code, Does.Contain("static float4x4 Transform = float4x4(_RunePropertyData[0],_RunePropertyData[1],_RunePropertyData[2],_RunePropertyData[3]);"));
    }

    [Test]
    public void SideEffectingIndexExpressionIsInsertedOnce()
    {
        var code = Code(Definition(Fragment(
            "Matrix4x4 Transform = Identity",
            "uint NextIndex() { return 1; }\nuint4 main() : SV_Target { return asuint(Transform[NextIndex()]); }")));
        Assert.That(code.Split("NextIndex()").Length - 1, Is.EqualTo(2), "One declaration plus one evaluation in lowered code.");
        Assert.That(code, Does.Contain("asuint(_RunePropertyData[NextIndex()])"));
    }

    [Test]
    public void InstancePropertiesModuleReadsBufferDirectlyAndKeepsValidation()
    {
        const string module = """"
            Module "Test/Instances"
            {
                InstanceProperties
                {
                    Vector2 Pair = (1, 2)
                    Matrix2x2 Transform = (1, 2, 3, 4)
                    Float Density = 0.5
                }
                Source = """
                    float Read(uint index)
                    {
                        InstanceProperties p;
                        if (!TryGetInstanceProperties(index, p)) return 0;
                        return p.Density + p.Pair.x + p.Transform[0][1] + p.Transform[1][0];
                    }
                """
            }
            """";
        var code = Code(Definition("Import \"instances.runemodule\"\n" + Fragment(
            "UInt Row = 0",
            "float4 main(float4 p : SV_Position) : SV_Target { Test::Instances::InstanceProperties v; if (!Test::Instances::TryGetInstanceProperties(uint(p.x), v)) return 0; return float4(Test::Instances::Read(uint(p.x)), v.Density, v.Pair.x, v.Transform[1][0]); }"),
            ("instances.runemodule", module)));
        Assert.That(code, Does.Contain("_RuneInstanceValid(index)"));
        Assert.That(code, Does.Contain("_RuneInstanceWord(index, 12u)"));
        Assert.That(code, Does.Contain("(_RuneInstanceFloat2(index, 0u)).x"));
        Assert.That(code, Does.Contain("(_RuneInstanceRow2(index, 4u, 0u)).y"));
        Assert.That(code, Does.Not.Contain("if (!TryGetInstanceProperties(index, p))"));
        Assert.That(code, Does.Contain("Test::Instances::_RuneInstanceValid(uint(p.x))"));
        Assert.That(code, Does.Contain("asfloat(Test::Instances::_RuneInstanceWord(uint(p.x), 12u))"));
        Assert.That(code, Does.Contain("(Test::Instances::_RuneInstanceFloat2(uint(p.x), 0u)).x"));
        Assert.That(code, Does.Contain("(Test::Instances::_RuneInstanceRow2(uint(p.x), 4u, 1u)).x"));
        Assert.That(code, Does.Not.Contain("Test::Instances::InstanceProperties v;"));
    }

    [Test]
    public void InstancePropertiesUnsupportedUsageKeepsExistingMaterialisation()
    {
        const string module = """"
            Module "Test/Instances"
            {
                InstanceProperties { Float Density = 0.5 }
                Source = """
                    float Read(uint index)
                    {
                        InstanceProperties p = GetInstanceProperties(index);
                        return p;
                    }
                """
            }
            """";
        var code = Code(Definition("Import \"instances.runemodule\"\n" + Fragment(
            "UInt Row = 0",
            "float4 main(float4 p : SV_Position) : SV_Target { Test::Instances::InstanceProperties v; if (!Test::Instances::TryGetInstanceProperties(uint(p.x), v)) return 0; v.Density = 3; return v.Density; }"),
            ("instances.runemodule", module)));
        Assert.That(code, Does.Contain("InstanceProperties p = GetInstanceProperties(index);"));
        Assert.That(code, Does.Contain("Test::Instances::TryGetInstanceProperties(uint(p.x), v)"));
        Assert.That(code, Does.Contain("v.Density = 3;"));
    }

    [Test]
    public void InstancePropertyGetWithoutTryGetIsOptimised()
    {
        const string module = """"
            Module "Test/Instances"
            {
                InstanceProperties
                {
                    Vector3 Center = (0, 0, 0)
                    Matrix4x4 Transform = Identity
                }
                Source = """
                    InstanceProperties Read(uint index)
                    {
                        InstanceProperties p = GetInstanceProperties(index);
                        return p;
                    }
                    float ReadField(uint index)
                    {
                        InstanceProperties p = GetInstanceProperties(index);
                        return p.Center.y + p.Transform[2][1];
                    }
                """
            }
            """";
        var code = Code(Definition("Import \"instances.runemodule\"\n" + Fragment(
            "UInt Row = 0",
            "float4 main() : SV_Target { return float4(Test::Instances::ReadField(4), 0, 0, 1); }"),
            ("instances.runemodule", module)));
        Assert.That(code, Does.Contain("_RuneInstanceFloat3(index, 0u)"));
        Assert.That(code, Does.Contain("(_RuneInstanceRow4(index, 4u, 2u)).y"));
        Assert.That(code, Does.Contain("InstanceProperties p = GetInstanceProperties(index);"));
        Assert.That(code, Does.Not.Contain("return p.Center.y + p.Transform[2][1];"));
    }
}
