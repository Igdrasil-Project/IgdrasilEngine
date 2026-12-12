using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class WindowTest
{
    [Test]
    public void StartWindowTest()
    {
        RequireCompiler();
        ForgeGameApplicationScenario.Run();
    }

    [Test]
    public void StartGameTest()
    {
        var compilerPath = RequireCompiler();
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message =>
        {
            ForgeValidationOutput.Write(message);
            if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message);
        });
        try
        {
            var device = Environment.GetEnvironmentVariable("IGDRASIL_TEST_VULKAN_DEVICE");
            using var context = string.IsNullOrWhiteSpace(device) ? ForgeContext.CreateVulkan(true) : ForgeContext.CreateVulkan(device,true);
            using var window = context.OpenWindow(new() { Width = 96, Height = 64, Title = "Rune asset window regression" });
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compilerPath);
            var definition = new RuneShaderDefinition(Path.Combine(TestContext.CurrentContext.TestDirectory,"Assets","test.shader"));
            using var pipeline = context.CreateRenderPipeline(definition,compiler);
            using var white = context.CreateTexture(1,1,[255,255,255,255],false);
            pipeline.Parameters.SetTexture("MainTex",white);
            pipeline.Parameters.SetVector("Tint",new FVector4(0,1,0,1));
            using var mesh = context.CreateMesh([
                new ForgeVertex(new(-1,-1,-2),new(0,0),new(0,0,1)),
                new ForgeVertex(new(3,-1,-2),new(2,0),new(0,0,1)),
                new ForgeVertex(new(-1,3,-2),new(0,2),new(0,0,1))],[0u,1u,2u]);
            using var target = context.CreateRenderTarget(new(32,32));
            for (var iteration = 0; iteration < 3; iteration++)
            {
                Assert.That(window.Update(),Is.True);
                using var frame = window.BeginFrame() ?? throw new AssertionException("No acquired Rune asset frame.");
                var schedule = new ForgeRenderSchedule();
                schedule.Submit(new("Game",pipeline,[pass => pass.Frame.Draw(mesh,pass.Material)]) { WindowTarget = target });
                schedule.Execute(frame,32,32,new ForgeView { ClearColor = new(0,0,0,1) });
                frame.Present();
                var pixels = target.ReadColorRgba8();
                Assert.That(pixels.AsSpan(4*(16*32+16),4).ToArray(),Is.EqualTo(new byte[] { 0,255,0,255 }));
            }
        }
        finally { ForgeLogging.SetCallback(null); }
        Assert.That(errors,Is.Empty,"Vulkan validation errors: "+string.Join("\n",errors));
    }

    private static string RequireCompiler()
    {
        var path = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and Vulkan validation layers.");
        return path!;
    }
}
