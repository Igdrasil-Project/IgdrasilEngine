namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class ForgeGpuProfilingIntegrationTests
{
    [Test]
    public void DeferredTimestampsPreserveBatchesAndTrackMixedPassesAcrossSlotReuse()
    {
        var compiler = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(compiler) || !File.Exists(compiler)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and a Vulkan display with validation layers.");
        ForgeGpuProfilingScenario.Run(compiler!);
    }
}
