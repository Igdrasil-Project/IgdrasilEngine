using System.Buffers.Binary;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Unit;

public partial class CompilationTests
{
    // SPIR-V OpDecorate: Binding=33, DescriptorSet=34. Both must decorate the same ID.
    private static void AssertDescriptor(byte[] data, uint binding, uint set = 0)
    {
        var bindings = new Dictionary<uint, uint>();
        var sets = new Dictionary<uint, uint>();
        uint W(int i) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i * 4, 4));
        for (int i = 5; i < data.Length / 4; i += (int)(W(i) >> 16))
        {
            if ((W(i) & 65535) != 71 || (W(i) >> 16) != 4) continue;
            if (W(i + 2) == 33) bindings[W(i + 1)] = W(i + 3);
            if (W(i + 2) == 34) sets[W(i + 1)] = W(i + 3);
        }
        Assert.That(bindings.Any(b => b.Value == binding && sets.TryGetValue(b.Key, out var s) && s == set), Is.True,
            $"Missing SPIR-V descriptor set {set}, binding {binding}.");
    }

    private static string ComputePass(string body) =>
        "RenderTarget \"Output\" {\nColorFormats Rgba8\nDepthFormat None\nStorage On\n}\n" +
        "Pass \"Main\" {\nTarget \"Output\"\nDraw Compute\nThreads 8 4 1\nDispatch Auto\n" + Stage("Compute", body) + "}\n";

    [TestCase(false)]
    [TestCase(true)]
    public void ComputeLocalSizeAndStorageBinding(bool explicitThreads)
    {
        var d = Definition(ComputePass((explicitThreads ? "[numthreads(8,4,1)] " : "") +
            "void main(uint3 id : SV_DispatchThreadID) { RuneStore(id.xy, float4(float2(id.xy),0,1)); }"));
        var a = Compile(Compiler(), Request(d, "Main", ShaderType.ComputeShader));
        AssertDescriptor(a.Data, 0);
        uint W(int i) => BinaryPrimitives.ReadUInt32LittleEndian(a.Data.AsSpan(i * 4, 4));
        bool found = false;
        for (int i = 5; i < a.Data.Length / 4; i += (int)(W(i) >> 16))
            if ((W(i) & 65535) == 16 && (W(i) >> 16) == 6 && W(i + 2) == 17)
                found |= W(i + 3) == 8 && W(i + 4) == 4 && W(i + 5) == 1;
        Assert.That(found, Is.True, "Expected OpExecutionMode LocalSize 8 4 1.");
    }

    [Test]
    public void ComputeRejectsMismatchedLocalSize()
    {
        var d = Definition(ComputePass("[numthreads(4,4,1)] void main(uint3 id : SV_DispatchThreadID) { RuneStore(id.xy, 1); }"));
        var error = Assert.Throws<ShaderCompilationException>((Action)(() => new IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering.RuneSemanticToSlangLowerer().Lower(Request(d, "Main", ShaderType.ComputeShader))));
        Assert.That(error!.Message, Does.Contain("numthreads"));
    }

    [Test]
    public void GeometryStageCompiles()
    {
        var d = Definition("Pass \"Main\" {\n" +
            Stage("Vertex", "float4 main(float3 p : POSITION) : SV_Position { return float4(p,1); }") +
            Stage("Geometry", "struct V { float4 p : SV_Position; }; [maxvertexcount(3)] void main(triangle V input[3], inout TriangleStream<V> stream) { for(int i=0;i<3;i++) stream.Append(input[i]); stream.RestartStrip(); }") +
            Stage("Fragment", "float4 main():SV_Target { return 1; }") + "}\n");
        var compiler = Compiler();
        foreach (var stage in d.Passes.Single().Stages) Compile(compiler, Request(d, "Main", stage.Type));
        Assert.That(d.Passes.Single().Stages.Any(s => s.Type == ShaderType.GeometryShader), Is.True);
    }

    [Test]
    public void ForgeMaterialDescriptorsSurviveCompilation()
    {
        var d = Definition("Properties {\nFloat Gain = 2\nTexture2D Albedo = \"white\"\n}\n" +
            Fullscreen("Main", "float4 main(float4 p:SV_Position):SV_Target { return Albedo.SampleLevel(p.xy,0) * Gain; }"));
        var a = Compile(Compiler(), Request(d, "Main", ShaderType.FragmentShader, true));
        AssertDescriptor(a.Data, 3);
        AssertDescriptor(a.Data, 4);
    }

    [Test]
    public void InstanceStorageDescriptorSurvivesCompilation()
    {
        var d = Definition("Import \"demo.runemodule\"\n" + Fullscreen("Main", "float4 main(float4 p:SV_Position):SV_Target { Demo::InstanceProperties v; bool ok = Demo::TryGetInstanceProperties(uint(p.x),v); return float4(v.Center,ok ? v.Density : 0); }"),
            ("demo.runemodule", "Module \"Demo\" {\nInstanceProperties {\nFloat Density = 2\nVector3 Center = (0,0,0)\n}\n}"));
        AssertDescriptor(Compile(Compiler(), Request(d, "Main", ShaderType.FragmentShader, true)).Data, 15);
    }

    [Test]
    public void ModuleDiagnosticNamesOriginalSource()
    {
        var d = Definition("Import \"broken.runemodule\"\n" + Fullscreen("Main", "float4 main():SV_Target { return Broken::Value(); }"),
            ("broken.runemodule", "Module \"Broken\" {\n" + Stage("Source", "float Value() { return MissingModuleValue; }") + "}"));
        var error = Assert.Throws<ShaderCompilationException>((Action)(() => Compile(Compiler(), Request(d, "Main", ShaderType.FragmentShader))));
        Assert.That(error!.Message, Does.Contain("broken.runemodule").And.Contain("MissingModuleValue"));
    }
}
