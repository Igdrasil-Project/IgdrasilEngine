using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class SlangLoweringTests
{
    private const string Pass = "Pass \"Main\" {\nDraw Fullscreen\nFragment = \"\"\"\nfloat4 main() : SV_Target { return 1; }\n\"\"\"\n}";
    private static RuneShaderDefinition Definition(string members, params (string Name, string Text)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "RuneSlangTests", "root.rune");
        var sources = files.ToDictionary(f => Path.Combine(Path.GetDirectoryName(root)!, f.Name), f => f.Text);
        return RuneShaderDefinition.ParseLinked("Shader \"Test\" {\n" + members + "\n" + Pass + "\n}", root, p => sources[p]);
    }
    private static RuneToSlangLoweringResult Lower(RuneShaderDefinition definition, ShaderType type = ShaderType.FragmentShader, bool forge = false)
    {
        var stage = definition.Passes.Single().Stages.Single(s => s.Type == type);
        return new RuneSemanticToSlangLowerer().Lower(new ShaderCompilationRequest(new ShaderCompilationTarget("Vulkan", ShaderArtifactFormat.SpirV), stage)
        { RuneDefinition = definition, PassName = "Main", UseForgeParameters = forge });
    }
    private static string Code(RuneShaderDefinition d, ShaderType type = ShaderType.FragmentShader, bool forge = false) => Lower(d, type, forge).Stage.Code!;
    private static (string, string) Module(string file, string name, string body) => (file, $"Module \"{name}\" {{\nSource = \"\"\"\n{body}\n\"\"\"\n}}");
    private const string Import = "Import \"demo.runemodule\"";
    private const string Requirement = "Requires \"Field\" As \"Demo::IField\"";
    private const string Dispatch = "Dispatch \"Field\" Takes \"Demo::Input\" Returns \"Demo::Output\" Calls \"Evaluate\"";
    private const string Demo = "struct Input { float x; }; struct Output { float x; }; interface IField { Output Evaluate(Input input); } struct A : IField { Output Evaluate(Input input) { Output o; o.x = input.x; return o; } } struct B : IField { Output Evaluate(Input input) { Output o; o.x = 2 * input.x; return o; } }";
    private static RuneShaderDefinition Dynamic() => Definition(Import + "\n" + Requirement + "\n" + Dispatch + "\nImplements \"Field\" With \"Demo::A\" At 2\nImplements \"Field\" With \"Demo::B\" At 7", Module("demo.runemodule", "Demo", Demo));

    [Test]
    public void NestedNamespacesAndDependencyOrder()
    {
        var d = Definition("Import \"a.runemodule\"\nImport \"b.runemodule\"", ("a.runemodule", "Module \"Outer/A\" {\nImport \"b.runemodule\"\nSource = \"\"\"\nfloat ConsumerMarker() { return B::DependencyMarker(); }\n\"\"\"\n}"), Module("b.runemodule", "B", "float DependencyMarker() { return 1; }"));
        var code = Code(d);
        Assert.That(code, Does.Contain("namespace Outer {").And.Contain("namespace A {"));
        Assert.That(code.IndexOf("float DependencyMarker()", StringComparison.Ordinal), Is.GreaterThanOrEqualTo(0));
        Assert.That(code.IndexOf("float ConsumerMarker()", StringComparison.Ordinal), Is.GreaterThan(code.IndexOf("float DependencyMarker()", StringComparison.Ordinal)));
        Assert.That(code.Split("float DependencyMarker()").Length, Is.EqualTo(2));
    }
    [Test]
    public void GeneratedVertexExcludesModulesAndDispatchers()
    {
        var d = Dynamic();
        var vertex = Lower(d, ShaderType.VertexShader).Stage;
        Assert.That(vertex.IsGenerated, Is.True);
        Assert.That(vertex.Code, Does.Not.Contain("namespace Demo").And.Not.Contain("namespace RuneContracts").And.Not.Contain("_rune_invoke_"));
        Assert.That(Code(d), Does.Contain("namespace Demo").And.Contain("namespace RuneContracts"));
    }
    [Test]
    public void FragmentSpecializationExcludesOtherStageSources()
    {
        var d = Definition(Import, ("demo.runemodule", "Module \"Demo\" {\nSource = \"\"\"\nfloat CommonMarker() { return 1; }\n\"\"\"\nVertex = \"\"\"\nfloat VertexMarker() { return 2; }\n\"\"\"\nFragment = \"\"\"\nfloat FragmentMarker() { return 3; }\n\"\"\"\nCompute = \"\"\"\nfloat ComputeMarker() { return 4; }\n\"\"\"\n}"));
        Assert.That(Code(d), Does.Contain("CommonMarker").And.Contain("FragmentMarker").And.Not.Contain("VertexMarker").And.Not.Contain("ComputeMarker"));
    }
    [Test]
    public void StaticContractEmitsAliasAndConstraint()
    {
        var d = Definition(Import + "\n" + Requirement + "\nImplements \"Field\" With \"Demo::A\"", Module("demo.runemodule", "Demo", Demo));
        Assert.That(Code(d), Does.Contain("typealias Field = Demo::A;").And.Contain("<T : Demo::IField>"));
    }
    [Test]
    public void DynamicContractPreservesIdsAndUnknownFallback()
    {
        var code = Code(Dynamic());
        Assert.That(code, Does.Contain("case 2u:").And.Contain("case 7u:").And.Contain("<Demo::A>(input)").And.Contain("<Demo::B>(input)").And.Contain("default: result = (Demo::Output)0; return false;"));
        Assert.That(code, Does.Not.Contain("case 0u:"));
    }
    [Test]
    public void InstancePropertiesRequireForgeLayout()
    {
        var d = Definition(Import, ("demo.runemodule", "Module \"Demo\" { InstanceProperties { Float Density = 2 } }"));
        Assert.Throws<ShaderCompilationException>((Action)(() => Lower(d)));
    }
    [Test]
    public void InstancePropertiesEmitTypedAccessAndBoundsChecks()
    {
        var d = Definition(Import, ("demo.runemodule", "Module \"Demo\" {\nInstanceProperties {\nFloat Density = 2\nVector3 Center = (0, 0, 0)\n}\n}"));
        var code = Code(d, forge: true);
        Assert.That(code, Does.Contain("struct InstanceProperties").And.Contain("float Density;").And.Contain("float3 Center;").And.Contain("TryGetInstanceProperties(uint index").And.Contain("index >= count").And.Contain("count - index <").And.Contain("values = (InstanceProperties)0;"));
        Assert.That(code, Does.Contain("GetInstanceProperties(uint index)"));
    }
    [Test]
    public void ExplicitPropertyBindingsEmitDeclarations()
    {
        var d = Definition("Properties { Float Exposure = 1 }\nBindings { Property Exposure -> exposure }");
        Assert.That(Code(d), Does.Contain("cbuffer RuneMaterialParameters").And.Contain("float exposure;"));
    }
    [Test]
    public void SourceMapSurvivesLowering()
    {
        var d = Definition(Import, Module("demo.runemodule", "Demo", Demo));
        var original = d.Passes.Single().Stages.Single(s => s.Type == ShaderType.FragmentShader).SourceMap!;
        var stage = Lower(d).Stage;
        Assert.That(stage.SourceMap, Is.Not.Null);
        Assert.That(stage.SourceMap!.Document, Is.EqualTo(original.Document));
        Assert.That(stage.SourceMap.FirstLine, Is.EqualTo(original.FirstLine));
        Assert.That(stage.SourceMap.GeneratedPrefixLines, Is.GreaterThan(0));
        Assert.That(stage.Code, Does.Contain($"#line {original.FirstLine + 1} ").And.Contain("demo.runemodule"));
    }
    [Test]
    public void RepeatedLoweringIsDeterministic()
    {
        var d = Dynamic();
        Assert.That(Code(d), Is.EqualTo(Code(d)));
    }
}
