using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Rendering;
using IgdrasilEngine.Engine.Rendering.Components;
using IgdrasilEngine.Engine.SceneManagement;
using IgdrasilEngine.Engine.Transformables;

namespace IgdrasilProjectTests.Tests.Integration;

internal static class ForgeScenePostProcessScenario
{
    internal static RuneShaderDefinition Effect(string name, string body) => RuneShaderDefinition.Parse(
        $$""""
        Shader "{{name}}"
        {
            RenderTarget "Scene"
            {
                External On
                ColorFormats Rgba8
                DepthFormat Depth32FloatStencil8
            }
            RenderTarget "Previous"
            {
                External On
                ColorFormats Rgba8
                DepthFormat Depth32FloatStencil8
            }
            Pass "Apply"
            {
                Scope Scene
                Draw Fullscreen
                Target Window
                InputColor "Previous"
                InputDepth "Scene"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                float4 main(float2 uv : TEXCOORD0) : SV_Target
                { float4 c = RuneSampleColor(uv); {{body}} return c; }
                """
            }
        }
        """");

    internal static void Run(string compilerPath, string? workbenchPath = null)
    {
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { ForgeValidationOutput.Write(message); if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            var device = Environment.GetEnvironmentVariable("IGDRASIL_TEST_VULKAN_DEVICE");
            using var context = string.IsNullOrWhiteSpace(device) ? ForgeContext.CreateVulkan(true) : ForgeContext.CreateVulkan(device,true);
            using var window = context.OpenWindow(new() { Width = 96, Height = 64, Title = "Independent camera effects" });
            using var triangle = context.CreateMesh([
                new ForgeVertex(new(-.6f,-.6f,0),new(0,0),new(0,0,1)),
                new ForgeVertex(new(.6f,-.6f,0),new(1,0),new(0,0,1)),
                new ForgeVertex(new(0,.6f,0),new(.5f,1),new(0,0,1))],[0u,1u,2u]);
            using var quad = context.CreateMesh([
                new ForgeVertex(new(-.4f,-.4f,0),new(0,0),new(0,0,1)),
                new ForgeVertex(new(.4f,-.4f,0),new(1,0),new(0,0,1)),
                new ForgeVertex(new(.4f,.4f,0),new(1,1),new(0,0,1)),
                new ForgeVertex(new(-.4f,.4f,0),new(0,1),new(0,0,1))],[0u,1u,2u,0u,2u,3u]);
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compilerPath);
            var original = RuneShaderDefinition.Parse(ForgeSceneExecutionScenario.Source);
            var geometry = original.Passes[0];
            var definition = workbenchPath is null ? new RuneShaderDefinition("OrdinaryGeometry",original.Properties,original.Bindings,
                [new(geometry.Name,geometry.Stages,geometry.RenderState,geometry.Execution! with { Target = "Window" })])
                : RuneShaderDefinition.Parse(File.ReadAllText(Path.Combine(workbenchPath,"Shaders","diffuse.rune")));
            using var material = context.CreateMaterial(compiler.Compile(definition));
            using var pipeline = context.CreateRenderPipeline(definition,compiler);
            var firstDefinition = workbenchPath is null ? Effect("HalfRed","if (any(RuneColorSize() != RuneDepthSize()) || any(abs(RuneColorTexelSize()*float2(RuneColorSize())-1)>0.00001) || any(RuneTextureSize(RuneColor)!=RuneColorSize())) return float4(1,0,1,1); c.r *= 0.5; c.b = RuneSampleDepth(uv) < 1 ? 0.25 : 0;")
                : RuneShaderDefinition.Parse(File.ReadAllText(Path.Combine(workbenchPath,"Shaders","ssr-effect.rune")));
            using var first = context.CreateRenderPipeline(firstDefinition,compiler);
            var secondDefinition = workbenchPath is null ? Effect("HalfGreen","c.g *= 0.5; c.b *= 2;")
                : RuneShaderDefinition.Parse(File.ReadAllText(Path.Combine(workbenchPath,"Shaders","sscs-effect.rune")));
            using var second = context.CreateRenderPipeline(secondDefinition,compiler);
            using var white = context.CreateTexture(1,1,[255,255,255,255],false); material.SetTexture(white);
            var scene = new Scene();
            var cameraEntity = new Entity(); cameraEntity.AddComponent(new FTransform3D());
            var camera = new SceneCamera { BackgroundColor = new(0,0,0,1) };
            var firstEffect = new ScenePostEffect(first);
            if (first.Parameters.Has("OriginalSceneColor")) firstEffect.TextureInputs.Add("OriginalSceneColor",new("Scene"));
            var secondEffect = new ScenePostEffect(second);
            camera.PostProcessing.Add(firstEffect); camera.PostProcessing.Add(secondEffect);
            cameraEntity.AddComponent(camera); scene.Entities.Add(cameraEntity);
            var a = new Entity(); a.AddComponent(new FTransform3D { Position = new(-.3f,0,-2) });
            a.AddComponent(new MeshRenderer { Mesh = triangle, Material = material, MeshIndex = 0 });
            var b = new Entity(); b.AddComponent(new FTransform3D { Position = new(.35f,0,-1.5f) });
            b.AddComponent(new MeshRenderer { Mesh = quad, Pipeline = pipeline, MeshIndex = 2 });
            scene.Entities.Add(a); scene.Entities.Add(b);
            if (workbenchPath is null) material.SetUInt("ExpectedId",context.ObjectIds.GetOrCreate(a.GUID,0,ForgeObjectIdMode.EntityMesh));
            else material.SetTexture("Albedo",white);
            material.SetVector("Tint",new IgdrasilEngine.Engine.Mathematics.Vectors.FVector4(1,0,0,1));
            if (workbenchPath is null) pipeline.Parameters.SetUInt("ExpectedId",context.ObjectIds.GetOrCreate(b.GUID,2,ForgeObjectIdMode.EntityMesh));
            else pipeline.Parameters.SetTexture("Albedo",white);
            pipeline.Parameters.SetVector("Tint",new IgdrasilEngine.Engine.Mathematics.Vectors.FVector4(0,1,0,1));
            using var renderer = new SceneRenderer();
            byte[]? previousPixels = null; (uint,uint,float)? previousSize = null; var iteration = 0;
            foreach (var size in new[] { (64u,48u,1f),(96u,64u,.5f),(65u,49u,.5f),(65u,49u,.5f) })
            {
                camera.RenderScale = size.Item3;
                using var output = context.CreateRenderTarget(new(size.Item1,size.Item2));
                var counts = new Dictionary<string,int>();
                void Count(string key) => counts[key] = counts.GetValueOrDefault(key)+1;
                renderer.PassExecuted += Count;
                using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No camera effect frame."))
                {
                    if (renderer.Draw(scene,frame,output) != 2) throw new InvalidOperationException("Scene draw count must include pipeline geometry.");
                    frame.Present();
                }
                renderer.PassExecuted -= Count;
                if (firstDefinition.Passes.Any(pass => counts.GetValueOrDefault("Effect0000/"+pass.Name) != 1) || secondDefinition.Passes.Any(pass => counts.GetValueOrDefault("Effect0001/"+pass.Name) != 1))
                    throw new InvalidOperationException("Each camera effect must execute exactly once, independent of object count.");
                var pixels = output.ReadColorRgba8();
                if (previousSize == size && previousPixels is not null && !pixels.SequenceEqual(previousPixels))
                    throw new InvalidOperationException("Reversing ECS entity submission changed opaque camera output.");
                previousSize = size; previousPixels = pixels;
                bool Contains(int r,int g,int blue) => Enumerable.Range(0,pixels.Length/4).Count(pixel =>
                    Math.Abs(pixels[pixel*4]-r) <= 1 && Math.Abs(pixels[pixel*4+1]-g) <= 1 &&
                    Math.Abs(pixels[pixel*4+2]-blue) <= 2 && pixels[pixel*4+3] == 255) > 5;
                if (workbenchPath is null && (!Contains(128,0,128) || !Contains(0,128,128)))
                    throw new InvalidOperationException("Two camera effects must consume completed color/depth from both ordinary mesh types.");
                if (workbenchPath is not null && !Enumerable.Range(0,pixels.Length/4).Any(pixel => pixels[pixel*4]>0 || pixels[pixel*4+1]>0 || pixels[pixel*4+2]>0))
                    throw new InvalidOperationException("Workbench diffuse/SSR GPU execution produced no scene contribution.");
                using var sceneColor = renderer.GetSceneColorTexture();
                if (renderer.SceneSize.Width != Math.Max(1,(uint)(size.Item1*size.Item3)) || renderer.SceneSize.Height != Math.Max(1,(uint)(size.Item2*size.Item3)))
                    throw new InvalidOperationException("Camera rendering scale did not resize the scene resources.");
                scene.Entities.Remove(a); scene.Entities.Remove(b);
                scene.Entities.Add(iteration % 2 == 0 ? b : a); scene.Entities.Add(iteration % 2 == 0 ? a : b); iteration++;
            }
            if (workbenchPath is not null)
            {
                foreach (var mode in new[] { "both", "no-SSR", "no-SSCS", "reverse" })
                {
                    firstEffect.Enabled = mode != "no-SSR"; secondEffect.Enabled = mode != "no-SSCS";
                    camera.PostProcessing.Clear();
                    foreach (var effect in mode == "reverse" ? new[] { secondEffect,firstEffect } : new[] { firstEffect,secondEffect }) camera.PostProcessing.Add(effect);
                    using var output = context.CreateRenderTarget(new(64,48));
                    using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No Workbench chain frame."))
                    { renderer.Draw(scene,frame,output); frame.Present(); }
                    var expected = camera.PostProcessing.Where(effect => effect.Enabled).ToArray();
                    var executed = renderer.CompositionDiagnostics.Where(step => step.Enabled && step.Instance != "Presentation").ToArray();
                    if (executed.Length != expected.Sum(effect => effect.Pipeline.Plan.Passes.Count)) throw new InvalidOperationException("Disabling one Workbench effect changed another effect's execution.");
                    if (expected.Length == 2 && !executed.Last().Inputs.Any(input => input.Contains("SceneRenderer/Ping0",StringComparison.Ordinal)))
                        throw new InvalidOperationException("The second Workbench effect did not read the accumulated first effect.");
                    var pixels = output.ReadColorRgba8();
                    if (!Enumerable.Range(0,pixels.Length/4).Any(pixel => pixels[pixel*4]>0 || pixels[pixel*4+1]>0 || pixels[pixel*4+2]>0)) throw new InvalidOperationException("Workbench chain lost scene color.");
                    Console.WriteLine($"WORKBENCH {mode}: {string.Join(" -> ",expected.Select(effect => ReferenceEquals(effect,firstEffect) ? "SSR" : "SSCS"))}");
                }
                firstEffect.Enabled = secondEffect.Enabled = true;
            }
            // Replace images while earlier frames may still be in flight. No readback/WaitIdle between these frames.
            for (var index = 0; index < 6; index++)
            {
                camera.RenderScale = index % 2 == 0 ? 1 : .5f;
                var output = context.CreateRenderTarget(new((uint)(64+index*8),48));
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No in-flight replacement frame.");
                renderer.Draw(scene,frame,output);
                output.Dispose(); // Native queued pass snapshots must retain its attachments.
                frame.Present();
            }
        }
        finally { ForgeLogging.SetCallback(null); }
        if (!errors.IsEmpty) throw new InvalidOperationException(string.Join("\n",errors.Distinct()));
    }
}
