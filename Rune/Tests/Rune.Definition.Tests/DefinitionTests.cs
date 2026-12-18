using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class DefinitionTests
{
    private const string Pass = "Pass \"Main\" {\nDraw Fullscreen\nFragment = \"\"\"\nfloat4 main() : SV_Target { return 1; }\n\"\"\"\n}";
    private static string Shader(string members) => "Shader \"Test\" {\n" + members + "\n" + Pass + "\n}";
    private static RuneShaderDefinition Lower(string text, params (string Name, string Text)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "RuneDefinitionTests", "root.rune");
        var sources = files.ToDictionary(f => Path.Combine(Path.GetDirectoryName(root)!, f.Name), f => f.Text);
        var linked = RuneLinker.Link(RuneSemanticAnalyzer.Analyze(root, new RuneSourceText(root, text), p => new RuneSourceText(p, sources[p])));
        Assert.That(linked.IsSuccess, Is.True, string.Join("\n", linked.Diagnostics.Select(d => d.Message)));
        return RuneDefinitionLowerer.LowerProgram(linked, p => sources[p]);
    }

    [Test]
    public void PropertyValuesAndDisplayNamesSurviveLowering()
    {
        var d = Lower(Shader("Properties {\nFloat Exposure \"Exposure value\" = 1.5\nInt Steps = 64\n}"));
        Assert.That(d.Name, Is.EqualTo("Test"));
        Assert.That(d.Properties.Count, Is.EqualTo(2));
        Assert.That(d.Properties[0].DisplayName, Is.EqualTo("Exposure value"));
        Assert.That(d.Properties[0].CreateDefaultValue(), Is.EqualTo(1.5f));
        Assert.That(d.Properties[1].CreateDefaultValue(), Is.EqualTo(64));
    }

    [Test]
    public void BindingsPreserveNamesAndTranspose()
    {
        var d = Lower(Shader("Properties { Float Exposure = 1 }\nBindings {\nProperty Exposure -> exposure\nEngine ObjectToWorld -> model_matrix transpose\n}"));
        Assert.That(d.Bindings.Count, Is.EqualTo(2));
        Assert.That(d.Bindings[0].SourceName, Is.EqualTo("Exposure"));
        Assert.That(d.Bindings[0].TargetName, Is.EqualTo("exposure"));
        Assert.That(d.Bindings[0].Transpose, Is.False);
        Assert.That(d.Bindings[1].Transpose, Is.True);
    }

    [Test]
    public void FullscreenStageIsGeneratedAndFragmentIsAuthored()
    {
        var d = Lower(Shader(""));
        var stages = d.Passes.Single().Stages;
        Assert.That(stages.Count, Is.EqualTo(2));
        Assert.That(stages.Single(s => s.Type == ShaderType.VertexShader).IsGenerated, Is.True);
        var fragment = stages.Single(s => s.Type == ShaderType.FragmentShader);
        Assert.That(fragment.IsGenerated, Is.False);
        Assert.That(fragment.Code, Does.Contain("return 1;"));
        Assert.That(fragment.SourceMap, Is.Not.Null);
        Assert.That(Path.GetFileName(fragment.SourceMap!.Document), Is.EqualTo("root.rune"));
    }

    [Test]
    public void InheritedOverridePreservesOtherProperties()
    {
        var d = Lower("Shader \"Child\" Extends \"base.runebase\" {\nOverride Property \"Exposure\"\nProperties { Float Exposure = 2 }\n}",
            ("base.runebase", "Abstract Shader \"Base\" {\nProperties {\nFloat Exposure = 1\nInt Steps = 64\n}\n" + Pass + "\n}"));
        Assert.That(d.Properties.Single(p => p.Name == "Exposure").CreateDefaultValue(), Is.EqualTo(2f));
        Assert.That(d.Properties.Single(p => p.Name == "Steps").CreateDefaultValue(), Is.EqualTo(64));
        Assert.That(d.Passes.Single().Name, Is.EqualTo("Main"));
    }

    [Test]
    public void RenderTargetAndExecutionAreLowered()
    {
        var d = Lower(Shader("RenderTarget \"Scene\" {\nColorFormats Rgba8 Rgba16Float\nColorNames Color Normal\nDepthFormat None\nExternal On\n}"));
        var target = d.RenderTargets.Single();
        Assert.That(target.Name, Is.EqualTo("Scene"));
        Assert.That(target.ColorFormats.Count, Is.EqualTo(2));
        Assert.That(target.ColorNames, Is.EqualTo(new[] { "Color", "Normal" }));
        Assert.That(target.External, Is.True);
        Assert.That(d.Passes.Single().Execution!.Draw.ToString(), Is.EqualTo("Fullscreen"));
    }

    [Test]
    public void ModuleCodeIsExcludedFromGeneratedVertex()
    {
        var d = Lower(Shader("Import \"math.runemodule\""), ("math.runemodule", "Module \"Math\" {\nSource = \"\"\"\nfloat Marker() { return 2; }\n\"\"\"\n}"));
        Assert.That(d.GetModulesForStage("Main", ShaderType.VertexShader).Any(m => m.Code.Contains("Marker")), Is.False);
        Assert.That(d.GetModulesForStage("Main", ShaderType.FragmentShader).Single(m => m.Name == "Math").Code, Does.Contain("Marker"));
    }

    [Test]
    public void InstanceSchemaRetainsTypedDefaults()
    {
        var d = Lower(Shader("Import \"medium.runemodule\""), ("medium.runemodule", "Module \"Medium\" { InstanceProperties { Float Density = 2 } }"));
        var schema = d.InstanceSchemas.Single();
        Assert.That(schema.Module, Is.EqualTo("Medium"));
        Assert.That(schema.Properties.Single().Name, Is.EqualTo("Density"));
        Assert.That(schema.Properties.Single().CreateDefaultValue(), Is.EqualTo(2f));
        Assert.That(d.Properties.Count(p => p.Type.ToString() == "StorageBuffer"), Is.EqualTo(1));
    }

    [Test]
    public void InvalidLinkedProgramCannotBecomeRuntimeDefinition()
    {
        var path = Path.Combine(Path.GetTempPath(), "invalid.rune");
        var linked = RuneLinker.Link(RuneSemanticAnalyzer.Analyze(path, new RuneSourceText(path, Shader("Requires \"Field\" As \"Demo::IField\"")), p => throw new FileNotFoundException(p)));
        Assert.That(linked.IsSuccess, Is.False);
        Assert.Throws<FormatException>((Action)(() => RuneDefinitionLowerer.LowerProgram(linked)));
    }
}
