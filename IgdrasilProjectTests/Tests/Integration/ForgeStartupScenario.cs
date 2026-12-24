using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.Runtime;

namespace IgdrasilProjectTests.Tests.Integration;

internal static class ForgeStartupScenario
{
    internal static void Run(string compilerPath)
    {
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { ForgeValidationOutput.Write(message); if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            using var application = new GameApplication(new GameApplicationOptions
            {
                DeviceName = Environment.GetEnvironmentVariable("IGDRASIL_TEST_VULKAN_DEVICE"), EnableValidation = true,
                Window = new() { Width = 64, Height = 48, Title = "Cooperative startup" }
            });
            ForgeRenderTarget? visual = null;
            var owner = Environment.CurrentManagedThreadId;
            var loadingCallbacks = 0;
            application.LoadingRendering += (frame, elapsed) =>
            {
                Require(Environment.CurrentManagedThreadId == owner && application.IsLoading && elapsed >= 0,"Loading escaped its owner thread/phase.");
                visual ??= application.Graphics.CreateRenderTarget(new(8,8) { DepthFormat = ForgeRenderTargetDepthFormat.None });
                frame.SetView(new ForgeView { ClearColor = new(0,1,0,1) });
                frame.BeginPass(visual); frame.EndPass();
                loadingCallbacks++;
                // Recursive pumps from a loading visual must not acquire another frame.
                application.PumpLoadingFrame();
            };
            application.Loaded += () =>
            {
                Require(loadingCallbacks == 1 && application.PresentedFrames == 0,"First visual must precede Loaded, without advancing gameplay.");
                var compiler = new VulkanSlangShaderCompiler(compilerPath,application.PumpLoadingFrame,cacheEnabled:false);
                compiler.Compile(new ShaderCompilationRequest(new ShaderCompilationTarget("Vulkan",ShaderArtifactFormat.SpirV),
                    new ShaderStageDefinition(ShaderType.FragmentShader,ShaderSourceLanguage.Slang,"main",null,"float4 main() : SV_Target { return 1; }")));
                Require(loadingCallbacks > 1,"Slang wait did not repaint the loading visual.");
            };
            application.FramePresented += _ =>
            {
                Require(!application.IsLoading && application.PresentedFrames == 1,"Startup frames leaked into game timing.");
                var pixel = visual!.ReadColorRgba8();
                Require(pixel[0] == 0 && pixel[1] == 255 && pixel[2] == 0,"Custom loading target has incorrect GPU contents.");
                application.RequestClose();
            };
            application.Closing += () => visual?.Dispose();
            application.Run();
            Require(application.LoadingFramesPresented > 1 && application.PresentedFrames == 1,"Loading/game frame counters are incorrect.");
            Console.WriteLine($"STARTUP_GPU_OK: {application.LoadingFramesPresented} loading frames, {application.LoadingDuration.TotalMilliseconds:F0} ms");
        }
        finally { ForgeLogging.SetCallback(null); }
        if (!errors.IsEmpty) throw new InvalidOperationException(string.Join("\n",errors.Distinct().Take(8)));
    }

    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
