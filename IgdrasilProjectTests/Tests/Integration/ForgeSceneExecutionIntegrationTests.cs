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
    public void WorkbenchDiffuseAndSsrExecuteAsIndependentGeometryAndCameraEffect()
    {
        var compiler = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        var folder = Environment.GetEnvironmentVariable("IGDRASIL_TEST_WORKBENCH");
        if (string.IsNullOrWhiteSpace(compiler) || !File.Exists(compiler) || string.IsNullOrWhiteSpace(folder))
            Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and IGDRASIL_TEST_WORKBENCH.");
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
