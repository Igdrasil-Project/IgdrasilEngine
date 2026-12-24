namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture, NonParallelizable]
public class ForgeStartupIntegrationTests
{
    [Test]
    public void LoadingVisualRendersBeforeAndDuringCompilationWithoutAdvancingGameplay()
    {
        var compiler = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(compiler) || !File.Exists(compiler)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and Vulkan with validation layers.");
        ForgeStartupScenario.Run(compiler!);
    }
}
