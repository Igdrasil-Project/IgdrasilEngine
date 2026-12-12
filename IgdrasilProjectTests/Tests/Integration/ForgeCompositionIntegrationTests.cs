namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture, NonParallelizable]
public class ForgeCompositionIntegrationTests
{
    [Test]
    public void IndependentEffectsComposeInConfiguredOrder()
    {
        var tool = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires Slang and Vulkan validation.");
        ForgeCompositionScenario.Run(tool!);
    }
}
