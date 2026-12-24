using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilProjectTests.Tests.Integration;
using IgdrasilEngine.Editor.Tools;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ForgeRenderScheduleTests
{
    [Test]
    public void DependenciesPrecedePriorityAndIndependentGeometryPrecedesPostProcessing()
    {
        var source = RuneShaderDefinition.Parse(ForgeSceneExecutionScenario.Source);
        var a = new ForgeRenderPipelinePlan(source);
        var geometry = source.Passes[0];
        var b = new ForgeRenderPipelinePlan(new RuneShaderDefinition([new("Other",geometry.Stages,geometry.RenderState,new() { Order = 100 })]));
        var schedule = new ForgeRenderSchedulePlan([KeyValuePair.Create("B",b),KeyValuePair.Create("A",a)]);
        Assert.That(schedule.Passes.Select(pass => pass.Key),Is.EqualTo(new[] { "A/Geometry","B/Other","A/Inspect" }));
        var reversed = new ForgeRenderSchedulePlan([KeyValuePair.Create("A",a),KeyValuePair.Create("B",b)]);
        Assert.That(reversed.Passes,Is.EqualTo(schedule.Passes));
    }

    [Test]
    public void LocalDependenciesRoundTripAndOverrideOrder()
    {
        var source = RuneShaderDefinition.Parse(ForgeSceneExecutionScenario.Source);
        var passes = source.Passes.Select(pass => new ShaderPassDefinition(pass.Name,pass.Stages,pass.RenderState,
            pass.Name == "Inspect" ? pass.Execution! with { Order = -100, After = "Geometry", Scope = ShaderPassScope.Scene } : pass.Execution)).Reverse();
        var definition = new RuneShaderDefinition(source.Name,source.Properties,source.Bindings,passes,source.RenderTargets);
        var loaded = RuneShaderDefinition.Parse(definition.ToEditable("Schedule"));
        Assert.That(loaded.Passes.Select(pass => pass.Execution),Is.EqualTo(definition.Passes.Select(pass => pass.Execution)));
        Assert.That(new ForgeRenderPipelinePlan(loaded).Passes.Select(pass => pass.Name),Is.EqualTo(new[] { "Geometry","Inspect" }));
    }

    [Test]
    public void UnknownDependenciesAndCyclesAreRejected()
    {
        var stage = RuneShaderDefinition.Parse(ForgeSceneExecutionScenario.Source).Passes[0].Stages;
        ForgeRenderPipelinePlan Plan(string name, string after) => new(new RuneShaderDefinition([new(name,stage,null,new() { After = after })]));
        Assert.Throws<ArgumentException>((Action)(() => Plan("A","missing")));
        Assert.Throws<ArgumentException>((Action)(() => Plan("A","A")));
        Assert.Throws<ArgumentException>((Action)(() => new ForgeRenderSchedulePlan([KeyValuePair.Create("A",Plan("One","B/Two"))])));
        Assert.Throws<ArgumentException>((Action)(() => new ForgeRenderSchedulePlan([
            KeyValuePair.Create("A",Plan("One","B/Two")),KeyValuePair.Create("B",Plan("Two","A/One"))])));
    }

    [Test]
    public void ExternalTargetsRequireExplicitDeclarationAndPreserveMetadata()
    {
        var source = RuneShaderDefinition.Parse(ForgeSceneExecutionScenario.Source);
        var imported = new ShaderRenderTargetDefinition("Scene",[ForgeRenderTargetColorFormat.Rgba8]) { External = true };
        var effect = source.Passes[1];
        var definition = new RuneShaderDefinition("External",source.Properties,source.Bindings,[effect],[imported,source.RenderTargets[1]]);
        var loaded = RuneShaderDefinition.Parse(definition.ToEditable("External"));
        Assert.That(loaded.RenderTargets[0].External,Is.True);
        Assert.That(loaded.RenderTargets,Is.EqualTo(definition.RenderTargets));
        Assert.That(new ForgeRenderPipelinePlan(loaded).Passes.Count,Is.EqualTo(1));
        var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory,"shared-target-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder,"shared.rune"); File.WriteAllText(file,loaded.ToEditable("External"));
            var compiled = VulkanShaderAssetPrecompiler.Compile(file,new ShaderCompilerLibrary([new RecordingSpirVCompiler()]));
            var bundle = new AssetBundle(); var id = Guid.NewGuid(); bundle.Serialize(id,compiled);
            var serializer = new AssetBundleBinarySerializer();
            var restored = (SpirVShaderDefinition)serializer.Deserialize(serializer.Serialize(bundle))!.Deserialize(id);
            Assert.That(restored.RenderTargets,Is.EqualTo(loaded.RenderTargets));
            Assert.That(restored.RenderTargets[0].External,Is.True);
        }
        finally { Directory.Delete(folder,true); }
        var local = new RuneShaderDefinition("Local",source.Properties,source.Bindings,[effect],source.RenderTargets);
        Assert.Throws<ArgumentException>((Action)(() => new ForgeRenderPipelinePlan(local)));
    }

    [Test]
    public void SlashInExistingPassNamesDoesNotTurnLocalDependenciesIntoExternalOnes()
    {
        var stages = RuneShaderDefinition.Parse(ForgeSceneExecutionScenario.Source).Passes[0].Stages;
        var plan = new ForgeRenderPipelinePlan(new RuneShaderDefinition([
            new("Second",stages,null,new() { After = "Forward/Depth", Order = -1 }),
            new("Forward/Depth",stages)]));
        Assert.That(new ForgeRenderSchedulePlan([KeyValuePair.Create("A",plan)]).Passes.Select(pass => pass.Key),
            Is.EqualTo(new[] { "A/Forward/Depth","A/Second" }));
    }
}
