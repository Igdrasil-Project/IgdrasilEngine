using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class ForgeSceneExecutionIntegrationTests
{
    [Test]
    public void AcquiredWindowDimensionsSurviveMaximizedResizeAndMinimizedRestore()
    {
        var compiler = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(compiler) || !File.Exists(compiler)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and Vulkan validation layers.");
        ForgeWindowResizeScenario.Run(compiler!);
    }
    [Test]
    public void WorkbenchDiffuseAndUnmodifiedSsrFragmentExecuteAsIndependentCameraEffect()
    {
        var compiler = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        var folder = Environment.GetEnvironmentVariable("IGDRASIL_TEST_WORKBENCH");
        if (string.IsNullOrWhiteSpace(compiler) || !File.Exists(compiler) || string.IsNullOrWhiteSpace(folder))
            Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and IGDRASIL_TEST_WORKBENCH.");
        var original = File.ReadAllText(Path.Combine(folder!,"Shaders","ssr.rune")).Replace("\r\n","\n");
        var effect = File.ReadAllText(Path.Combine(folder!,"Shaders","ssr-effect.rune")).Replace("\r\n","\n");
        string Fragment(string source)
        {
            const string header = "        Fragment = \"\"\"";
            var start = source.IndexOf(header,source.IndexOf("Pass \"SSR\"",StringComparison.Ordinal),StringComparison.Ordinal)+header.Length;
            return source[start..source.IndexOf("\"\"\"",start,StringComparison.Ordinal)];
        }
        Assert.That(Fragment(effect),Is.EqualTo(Fragment(original)));
        Assert.That(RuneShaderDefinition.Parse(effect).Properties,Is.EqualTo(RuneShaderDefinition.Parse(original).Properties));
        ForgeScenePostProcessScenario.Run(compiler!,folder);
    }
    [Test]
    public void CameraEffectsConsumeAllMaterialsAndExecuteOnceInAResizingChain()
    {
        var compiler = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(compiler) || !File.Exists(compiler)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and Vulkan validation layers.");
        ForgeScenePostProcessScenario.Run(compiler!);
    }
    [Test]
    public void DirectAndPipelineDrawsPreserveTransformsDepthParametersAndMeshIdentity()
    {
        var compiler = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(compiler) || !File.Exists(compiler)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and Vulkan validation layers.");
        ForgeSceneExecutionScenario.Equivalence(compiler!);
    }
}
