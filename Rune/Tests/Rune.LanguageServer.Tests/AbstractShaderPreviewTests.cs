using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;
using IgdrasilEngine.RuneTooling.Backends.Slang;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class AbstractShaderPreviewTests
{
    private const string Text = """"
        Abstract Shader "Tests/Base"
        {
            Import "field.runemodule"
            Requires "Sample" As "Field::IField"
            Dispatch "Sample" Takes "Field::Input" Returns "Field::Output" Calls "Evaluate"
            Properties
            {
                Float Gain = 1
            }
            Pass "Main"
            {
                Draw Fullscreen
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    float4 main() : SV_Target { return Gain; }
                """
            }
        }
        """";
    private const string Module = """"
        Module "Field"
        {
            Source = """
                struct Input { float value; };
                struct Output { float value; };
                interface IField { Output Evaluate(Input input); }
            """
        }
        """";

    private static RuneEditorSnapshot Snapshot()
    {
        var path = Path.Combine(Path.GetTempPath(), "abstract-preview.runebase");
        var snapshot = RuneEditorSnapshot.Create(new RuneSourceText(path, Text),
            p => Path.GetFileName(p) == "field.runemodule" ? Module : throw new FileNotFoundException(p));
        Assert.That(snapshot.Diagnostics, Is.Empty);
        Assert.That(snapshot.Definition, Is.Not.Null);
        return snapshot;
    }

    private static ShaderCompilationRequest Request(RuneEditorSnapshot snapshot)
    {
        var definition = snapshot.Definition!;
        var pass = definition.Passes.Single();
        var stage = pass.Stages.Single(s => s.Type == ShaderType.FragmentShader);
        return new(new("Vulkan", ShaderArtifactFormat.SpirV), stage)
        { RuneDefinition = definition, PassName = pass.Name, UseForgeParameters = true };
    }

    [Test]
    public async Task AbstractShaderDoesNotInvokeStandaloneCompiler()
    {
        var backend = new SlangAnalysisBackend("nonexistent-slangc");
        Assert.That(await backend.AnalyzeAsync(Snapshot(), CancellationToken.None), Is.Empty);
        Assert.That(backend.CompilerInvocations, Is.Zero);
    }

    [Test]
    public void AbstractPreviewIncludesPropertiesModulesAndDispatcher()
    {
        var snapshot = Snapshot();
        var request = Request(snapshot);
        var code = new RuneSemanticToSlangLowerer().LowerForEditor(request).Stage.Code;
        Assert.That(code, Does.Contain("Gain").And.Contain("namespace Field").And.Contain("namespace RuneContracts").And.Contain("bool Sample(uint implementationID"));
        Assert.That(snapshot.Definition!.IsAbstract, Is.True);
        Assert.That(snapshot.Definition.GetModulesForStage(request.PassName, request.Stage.Type).Any(m => m.Name == "RuneContracts"), Is.False);
    }

    [Test]
    public void RuntimeStillRejectsAbstractShader()
    {
        Assert.That((Action)(() => new RuneSemanticToSlangLowerer().Lower(Request(Snapshot()))),
            Throws.TypeOf<ShaderCompilationException>().With.Message.Contains("cannot be compiled on its own"));
    }
}
