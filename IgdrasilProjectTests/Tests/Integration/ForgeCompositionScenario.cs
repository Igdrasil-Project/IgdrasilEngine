using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Rendering;
using IgdrasilEngine.Engine.Rendering.Components;
using IgdrasilEngine.Engine.SceneManagement;
using IgdrasilEngine.Engine.Transformables;

namespace IgdrasilProjectTests.Tests.Integration;

internal static class ForgeCompositionScenario
{
    private const string Geometry = """"
        Shader "CompositionGeometry"
        {
            Pass "Geometry"
            {
                Draw Scene
                Target Window
                Vertex = """
                float4 main(float3 p : POSITION) : SV_Position { return float4(p.xy,0.4,1); }
                """
                Fragment = """
                float4 main() : SV_Target { return float4(0.4,0.4,0.4,1); }
                """
            }
        }
        """";

    internal static RuneShaderDefinition Effect() => RuneShaderDefinition.Parse(""""
        Shader "SameEffect"
        {
            Properties
            {
                Float Factor = 1
                Float Offset = 0
                Texture2D OriginalColor = "white"
            }
            RenderTarget "Scene"
            {
                External On
                DepthFormat Depth32FloatStencil8
            }
            RenderTarget "Previous"
            {
                External On
                DepthFormat None
            }
            RenderTarget "Output"
            {
                External On
                DepthFormat None
            }
            RenderTarget "Reflections"
            {
                DepthFormat None
            }
            Pass "SSR"
            {
                Order 1
                Scope Scene
                Draw Fullscreen
                Target "Reflections"
                InputColor "Previous"
                InputDepth "Scene"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                float4 main(float2 uv : TEXCOORD0) : SV_Target
                { float4 c = RuneSampleColor(uv); return float4(c.r*Factor+Offset,RuneSampleDepth(uv),OriginalColor.SampleLevel(uv,0).r,1); }
                """
            }
            Pass "Present"
            {
                Order 2
                After "SSR"
                Scope Scene
                Draw Fullscreen
                Target "Output"
                InputColor "Reflections"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                float4 main(float2 uv : TEXCOORD0) : SV_Target { return RuneSampleColor(uv); }
                """
            }
        }
        """");

    internal static void Run(string compilerPath)
    {
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { ForgeValidationOutput.Write(message); if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            var device = Environment.GetEnvironmentVariable("IGDRASIL_TEST_VULKAN_DEVICE");
            using var context = string.IsNullOrWhiteSpace(device) ? ForgeContext.CreateVulkan(true) : ForgeContext.CreateVulkan(device,true);
            using var window = context.OpenWindow(new() { Width = 64, Height = 48, Title = "Composition regression" });
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compilerPath);
            using var half = context.CreateRenderPipeline(Effect(),compiler);
            using var add = context.CreateRenderPipeline(Effect(),compiler);
            using var quarter = context.CreateRenderPipeline(Effect(),compiler);
            using var legacy = context.CreateRenderPipeline(ForgeScenePostProcessScenario.Effect("Legacy","c.r *= 0.5;"),compiler);
            half.Parameters.SetFloat("Factor",.5f);
            add.Parameters.SetFloat("Offset",.2f);
            quarter.Parameters.SetFloat("Factor",.25f);
            using var material = context.CreateMaterial(compiler.Compile(RuneShaderDefinition.Parse(Geometry)));
            using var white = context.CreateTexture(1,1,[255,255,255,255],false); material.SetTexture(white);
            using var mesh = context.CreateMesh([
                new ForgeVertex(new(-1,-1,0),new(0,0),new(0,0,1)),
                new ForgeVertex(new(3,-1,0),new(2,0),new(0,0,1)),
                new ForgeVertex(new(-1,3,0),new(0,2),new(0,0,1))],[0u,1u,2u]);
            var scene = new Scene();
            var entity = new Entity(); entity.AddComponent(new FTransform3D());
            var camera = new SceneCamera { BackgroundColor = new(.4f,.4f,.4f,1) };
            entity.AddComponent(camera); scene.Entities.Add(entity);
            var geometry = new Entity(); geometry.AddComponent(new FTransform3D());
            geometry.AddComponent(new MeshRenderer { Mesh = mesh, Material = material }); scene.Entities.Add(geometry);
            ScenePostEffect Register(ForgeRenderPipeline pipeline)
            {
                var effect = new ScenePostEffect(pipeline);
                effect.TextureInputs.Add("OriginalColor",new("Scene")); return effect;
            }
            var a = Register(half); var b = Register(add); var c = Register(quarter);
            using var renderer = new SceneRenderer();
            Check("No effects",.4f,[]);
            Check("Single",.2f,[a]);
            Check("A -> B",.4f,[a,b]);
            Require(renderer.CompositionDiagnostics.Select(step => step.Instance+"/"+step.Pass).SequenceEqual(
                new[] { "Effect0000/SSR","Effect0000/Present","Effect0001/SSR","Effect0001/Present","Presentation/Present" }),"Passes were interleaved.");
            var firstLocal = half.ReadColorRgba8("Reflections")[0]/255f;
            var secondLocal = add.ReadColorRgba8("Reflections")[0]/255f;
            Require(Math.Abs(firstLocal-.2f)<.01f && Math.Abs(secondLocal-.4f)<.01f,"Identical local names aliased.");
            camera.PostProcessing.Reverse();
            Require(ReferenceEquals(camera.PostProcessing[0],b),"Reverse must change the configured order in place.");
            Check("B -> A",.3f,[b,a]);
            Check("Same definition, distinct instance properties",.05f,[a,c]);
            b.Enabled = false; Check("Disabled",.2f,[a,b]); b.Enabled = true;
            a.Enabled = false; b.Enabled = false; Check("All disabled",.4f,[a,b]); a.Enabled = true; b.Enabled = true;
            Check("Legacy Window",.1f,[a,new ScenePostEffect(legacy)],checkInputs:false);
            foreach (var size in new[] { (96u,64u,.5f),(65u,49u,.5f),(64u,48u,1f) })
                Check("Resize",.4f,[a,b],size.Item1,size.Item2,size.Item3);
            var extraSource = Effect().ToString().Replace("Texture2D OriginalColor", "Texture2D ExtraColor = \"white\"\n        Texture2D OriginalColor")
                .Replace("    RenderTarget \"Scene\"", "    RenderTarget \"Extra\"\n    {\n        External On\n        ColorFormats Rgba8 Rgba8\n        DepthFormat None\n    }\n    RenderTarget \"Scene\"")
                .Replace("OriginalColor.SampleLevel(uv,0).r","ExtraColor.SampleLevel(uv,0).r");
            using var custom = context.CreateRenderPipeline(RuneShaderDefinition.Parse(extraSource),compiler);
            using var extra = context.CreateRenderTarget(new(64,48) { ColorFormats = [ForgeRenderTargetColorFormat.Rgba8,ForgeRenderTargetColorFormat.Rgba8],DepthFormat = ForgeRenderTargetDepthFormat.None });
            using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No external-input frame."))
            { frame.SetView(new ForgeView { ClearColor = new(.15f,.15f,.15f,1) }); frame.BeginPass(extra); frame.EndPass(); frame.Present(); }
            var customEffect = Register(custom); customEffect.Targets.Add("Extra",extra); customEffect.TextureInputs.Add("ExtraColor",new("Extra",1));
            Check("Named external attachment/property",.4f,[customEffect],expectedBlue:.15f);
            a.TextureInputs["OriginalColor"] = new("Output");
            camera.PostProcessing.Clear(); camera.PostProcessing.Add(a);
            using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No rejection frame."))
            {
                var rejected = false;
                try { renderer.Draw(scene,frame); } catch (InvalidOperationException) { rejected = true; }
                Require(rejected,"An effect cannot sample its own Output through a property route.");
            }
            a.TextureInputs["OriginalColor"] = new("Scene");
            var storedDefinition = Effect();
            var discardDefinition = new RuneShaderDefinition(storedDefinition.Name!,storedDefinition.Properties,storedDefinition.Bindings,
                storedDefinition.Passes.Select(pass => pass.Name == "Present"
                    ? new IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPassDefinition(pass.Name,pass.Stages,pass.RenderState,
                        pass.Execution! with { ColorStore = ForgeAttachmentStoreOperation.DontCare }) : pass),storedDefinition.RenderTargets);
            using var discarded = context.CreateRenderPipeline(discardDefinition,compiler);
            camera.PostProcessing.Clear(); camera.PostProcessing.Add(Register(discarded));
            using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No store rejection frame."))
            {
                var rejected = false;
                try { renderer.Draw(scene,frame); } catch (InvalidOperationException) { rejected = true; }
                Require(rejected,"An effect cannot discard the color consumed by subsequent composition.");
            }
            camera.PostProcessing.Clear(); camera.PostProcessing.Add(a); camera.PostProcessing.Add(b);
            // Replace images while earlier frames may remain in flight, with no readback in between.
            for (var index = 0; index < 6; index++)
            {
                camera.RenderScale = index%2 == 0 ? 1 : .5f;
                using var output = context.CreateRenderTarget(new((uint)(64+index*8),48));
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No in-flight frame.");
                renderer.Draw(scene,frame,output); frame.Present();
            }
            Console.WriteLine("COMPOSITION_A_TO_I_OK");

            void Check(string name, float expected, ScenePostEffect[] effects, uint width = 64, uint height = 48, float scale = 1, bool checkInputs = true, float expectedBlue = .4f)
            {
                camera.PostProcessing.Clear(); foreach (var effect in effects) camera.PostProcessing.Add(effect); camera.RenderScale = scale;
                using var output = context.CreateRenderTarget(new(width,height));
                using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No composition frame."))
                { Require(renderer.Draw(scene,frame,output)==1,"Geometry must render once."); frame.Present(); }
                var pixels = output.ReadColorRgba8();
                for (var pixel = 0; pixel < pixels.Length; pixel+=4)
                {
                    Require(Math.Abs(pixels[pixel]/255f-expected)<.012f,$"{name}: expected {expected:F3}, got {pixels[pixel]/255f:F3}.");
                    if (effects.Any(effect => effect.Enabled) && checkInputs)
                        Require(Math.Abs(pixels[pixel+1]/255f-.4f)<.012f && Math.Abs(pixels[pixel+2]/255f-expectedBlue)<.012f,"Original depth/color or named input was changed by composition.");
                }
                if (effects.Any(effect => effect.Enabled))
                    Require(renderer.SceneSize == ((uint)Math.Max(1,Math.Floor(width*(double)scale)),(uint)Math.Max(1,Math.Floor(height*(double)scale))),"Scene resize dimensions incorrect.");
                Console.WriteLine($"PASS {name}: {expected:F3}, {width}x{height}, scale {scale}");
            }
        }
        finally { ForgeLogging.SetCallback(null); }
        if (!errors.IsEmpty) throw new InvalidOperationException(string.Join("\n",errors));
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
