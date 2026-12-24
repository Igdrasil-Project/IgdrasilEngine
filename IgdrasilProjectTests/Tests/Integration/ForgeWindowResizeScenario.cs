using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Integration;

internal static class ForgeWindowResizeScenario
{
    internal static void Run(string compilerPath)
    {
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { ForgeValidationOutput.Write(message); if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            var device = Environment.GetEnvironmentVariable("IGDRASIL_TEST_VULKAN_DEVICE");
            using var context = string.IsNullOrWhiteSpace(device) ? ForgeContext.CreateVulkan(true) : ForgeContext.CreateVulkan(device,true);
            using var window = context.OpenWindow(new() { Width = 256, Height = 160, InitialState = ForgeWindowState.Maximized, Title = "Actual viewport resize validation" });
            var definition = RuneShaderDefinition.Parse("""" 
                Shader "ResizeDimensions"
                {
                    Properties
                    {
                        Vector4 Expected = (0,0,0,0)
                    }
                    RenderTarget "Half"
                    {
                        Scale 0.5
                        DepthFormat None
                    }
                    Pass "Check"
                    {
                        Target "Half"
                        Draw Fullscreen
                        DepthTest Off
                        DepthWrite Off
                        Fragment = """
                        float4 main() : SV_Target
                        {
                            bool ok = all(abs(float4(RuneViewportSize,RuneRenderTargetSize)-Expected)<0.001) &&
                                all(abs(RuneTexelSize*RuneRenderTargetSize-1)<0.00001);
                            return ok ? float4(0,1,0,1) : float4(1,0,0,1);
                        }
                        """
                    }
                }
                """");
            using var pipeline = context.CreateRenderPipeline(definition,VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compilerPath));
            void Render()
            {
                ForgeFrame? frame = null;
                for (var attempt = 0; frame is null && attempt < 100; attempt++)
                { window.Update(); frame = window.BeginFrame(); if (frame is null) Thread.Sleep(10); }
                using var acquired = frame ?? throw new InvalidOperationException("Window did not resume after resize.");
                var size = acquired.Size; var w = Math.Max(1,size.Width/2); var h = Math.Max(1,size.Height/2);
                pipeline.Parameters.SetVector("Expected",new IgdrasilEngine.Engine.Mathematics.Vectors.FVector4(size.Width,size.Height,w,h));
                pipeline.Execute(acquired,size.Width,size.Height); acquired.Present();
                var pixels = pipeline.ReadColorRgba8("Half");
                if (pixels.Length != w*h*4 || Enumerable.Range(0,pixels.Length/4).Any(index => pixels[index*4] != 0 || pixels[index*4+1] != 255))
                    throw new InvalidOperationException("Actual viewport/half-resolution dimensions failed after window recreation.");
            }
            Render();
            window.SetMinimized(true); window.Update();
            using (var minimized = window.BeginFrame()) minimized?.Cancel();
            window.SetMinimized(false); window.Update(); Render();
            foreach (var size in new[] { (256u,160u),(512u,320u),(320u,192u) })
            { window.SetSize(size.Item1,size.Item2); window.Update(); Render(); }
        }
        finally { ForgeLogging.SetCallback(null); }
        if (!errors.IsEmpty) throw new InvalidOperationException(string.Join("\n",errors.Distinct()));
    }
}
