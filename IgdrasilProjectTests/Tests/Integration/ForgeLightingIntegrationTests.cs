namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class ForgeLightingIntegrationTests
{
    [Test]
    public void SceneLightBuffersMaterialTexturesColorSpaceAndHdrHaveCorrectGpuValues()
    {
        var compiler=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(compiler) || !File.Exists(compiler)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and a Vulkan display with validation layers.");
        ForgeLightingScenario.Run(compiler!);
    }
}
