using System.Buffers.Binary;
using System.Text;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public partial class CompilationTests
{
    private static VulkanSlangShaderCompiler Compiler()
    {
        var path = SlangTestLocator.PathToCompiler.Value;
        TestContext.Progress.WriteLine($"Slang compiler: {path}");
        return new VulkanSlangShaderCompiler(path!, null, null, false, new() { Timeout = TimeSpan.FromSeconds(30) });
    }
    private static string Stage(string name, string body) => $"{name} = \"\"\"\n{body}\n\"\"\"\n";
    private static string Fullscreen(string name, string body) => $"Pass \"{name}\" {{\nDraw Fullscreen\n" + Stage("Fragment", body) + "}\n";
    private static RuneShaderDefinition Definition(string members, params (string Name, string Text)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "RuneCompilationTests", "root.rune");
        var sources = files.ToDictionary(f => Path.Combine(Path.GetDirectoryName(root)!, f.Name), f => f.Text);
        return RuneShaderDefinition.ParseLinked("Shader \"Test\" {\n" + members + "\n}", root, p => sources[p]);
    }
    private static ShaderCompilationRequest Request(RuneShaderDefinition d, string pass, ShaderType type, bool forge = false)
    {
        var stage = d.Passes.Single(p => p.Name == pass).Stages.Single(s => s.Type == type);
        return new(new("Vulkan", ShaderArtifactFormat.SpirV), stage, pass + "/" + type)
        { RuneDefinition = d, PassName = pass, UseForgeParameters = forge };
    }
    private static CompiledShaderArtifact Compile(VulkanSlangShaderCompiler compiler, ShaderCompilationRequest request)
    {
        var lowered = new RuneSemanticToSlangLowerer().Lower(request);
        var artifact = compiler.Compile(request.WithStage(lowered.Stage)).Artifacts.Single();
        Assert.That(artifact.Stage, Is.EqualTo(request.Stage.Type));
        Assert.That(artifact.Format, Is.EqualTo(ShaderArtifactFormat.SpirV));
        ShaderStageDefinition.ValidateSpirV(artifact.Data);
        var model = request.Stage.Type switch { ShaderType.VertexShader => 0u, ShaderType.GeometryShader => 3u, ShaderType.FragmentShader => 4u, ShaderType.ComputeShader => 5u, _ => throw new NotSupportedException() };
        var bytes = artifact.Data;
        uint Word(int index) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(index * 4, 4));
        bool found = false;
        for (int i = 5; i < bytes.Length / 4;)
        {
            uint instruction = Word(i);
            int count = (int)(instruction >> 16);
            Assert.That(count, Is.GreaterThan(0).And.LessThanOrEqualTo(bytes.Length / 4 - i));
            if ((instruction & 0xffff) == 15 && count >= 4 && Word(i + 1) == model)
            {
                var name = bytes.AsSpan((i + 3) * 4, (count - 3) * 4);
                int end = name.IndexOf((byte)0);
                if (end >= 0 && Encoding.UTF8.GetString(name[..end]) == artifact.EntryPoint) found = true;
            }
            i += count;
        }
        Assert.That(found, Is.True, "SPIR-V must contain the reported entry point with the correct execution model.");
        return artifact;
    }
    [TestCase(ShaderType.VertexShader)]
    [TestCase(ShaderType.FragmentShader)]
    public void FullscreenCompiles(ShaderType type) => Compile(Compiler(), Request(Definition(Fullscreen("Main", "float4 main():SV_Target { return float4(1,0,0,1); }")), "Main", type));

    [Test]
    public void SpecializedFragmentAndGeneratedVertexCompile()
    {
        var d = Definition("Import \"demo.runemodule\"\n" + Fullscreen("Main", "float4 main():SV_Target { return Demo::Color(); }"),
            ("demo.runemodule", "Module \"Demo\" {\n" + Stage("Fragment", "float4 Color() { return float4(0,1,0,1); }") + Stage("Vertex", "float InvalidVertex() { return MissingName; }") + "}"));
        var compiler = Compiler();
        Compile(compiler, Request(d, "Main", ShaderType.VertexShader));
        Compile(compiler, Request(d, "Main", ShaderType.FragmentShader));
    }
    private const string Demo = "struct Input { float x; }; struct Output { float x; }; interface IField { Output Evaluate(Input input); } struct A : IField { Output Evaluate(Input input) { Output o; o.x = input.x; return o; } }; struct B : IField { Output Evaluate(Input input) { Output o; o.x = 2 * input.x; return o; } };";
    [TestCase(false)]
    [TestCase(true)]
    public void ContractIsActuallyInvoked(bool dispatch)
    {
        var members = "Import \"demo.runemodule\"\nRequires \"Field\" As \"Demo::IField\"\n";
        if (dispatch) members += "Dispatch \"Field\" Takes \"Demo::Input\" Returns \"Demo::Output\" Calls \"Evaluate\"\nImplements \"Field\" With \"Demo::A\" At 2\nImplements \"Field\" With \"Demo::B\" At 7\n";
        else members += "Implements \"Field\" With \"Demo::A\"\n";
        var call = dispatch ? "Demo::Output o; bool ok = RuneContracts::Field(uint(p.x), i, o); return float4(o.x, (ok ? 1.0 : 0.0), 0, 1);" : "RuneContracts::Field f; Demo::Output o = f.Evaluate(i); return float4(o.x,0,0,1);";
        var d = Definition(members + Fullscreen("Main", "float4 main(float4 p:SV_Position):SV_Target { Demo::Input i; i.x = p.y; " + call + " }"), ("demo.runemodule", "Module \"Demo\" {\n" + Stage("Source", Demo) + "}"));
        Compile(Compiler(), Request(d, "Main", ShaderType.FragmentShader));
    }
    [Test]
    public void InstanceBufferIsActuallyRead()
    {
        var d = Definition("Import \"demo.runemodule\"\n" + Fullscreen("Main", "float4 main(float4 p:SV_Position):SV_Target { Demo::InstanceProperties v; bool ok = Demo::TryGetInstanceProperties(uint(p.x), v); return float4(v.Center, ok ? v.Density : 0); }"),
            ("demo.runemodule", "Module \"Demo\" {\nInstanceProperties {\nFloat Density = 2\nVector3 Center = (0,0,0)\n}\n}"));
        Compile(Compiler(), Request(d, "Main", ShaderType.FragmentShader, true));
    }
    [Test]
    public void MultiplePassesCompileIndependently()
    {
        var d = Definition(Fullscreen("First", "float4 main():SV_Target { return float4(1,0,0,1); }") + Fullscreen("Second", "float4 main():SV_Target { return float4(0,1,0,1); }"));
        var compiler = Compiler();
        foreach (var pass in d.Passes) foreach (var stage in pass.Stages) Compile(compiler, Request(d, pass.Name, stage.Type));
    }
    [Test]
    public void InvalidStageDoesNotPoisonNextCompilation()
    {
        var compiler = Compiler();
        var d = Definition(Fullscreen("Broken", "float4 main():SV_Target { return MissingRuneSymbol; }") + Fullscreen("Valid", "float4 main():SV_Target { return 1; }"));
        var error = Assert.Throws<ShaderCompilationException>((Action)(() => Compile(compiler, Request(d, "Broken", ShaderType.FragmentShader))));
        Assert.That(error!.Message, Does.Contain("MissingRuneSymbol"));
        Compile(compiler, Request(d, "Valid", ShaderType.FragmentShader));
    }
}
