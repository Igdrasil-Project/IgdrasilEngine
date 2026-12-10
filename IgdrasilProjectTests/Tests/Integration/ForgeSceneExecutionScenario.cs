using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.Mathematics.Matrices;

namespace IgdrasilProjectTests.Tests.Integration;

internal static class ForgeSceneExecutionScenario
{
    internal const string Source = """"
        Shader "SceneExecution"
        {
            Properties
            {
                Vector4 Tint = (1,0,0,1)
                UInt ExpectedId = 0
            }
            RenderTarget "Scene"
            {
                ColorFormats Rgba8
                DepthFormat Depth32FloatStencil8
            }
            RenderTarget "Result"
            {
                ColorFormats Rgba8
                DepthFormat None
            }
            Pass "Geometry"
            {
                Target "Scene"
                Draw Scene
                Vertex = """
                [[vk::binding(0,0)]] cbuffer Frame { float4 Columns[15]; };
                float4 main(float3 p : POSITION) : SV_Position
                {
                    float4x4 model = transpose(float4x4(Columns[0],Columns[1],Columns[2],Columns[3]));
                    float4x4 view = transpose(float4x4(Columns[4],Columns[5],Columns[6],Columns[7]));
                    return mul(RuneProjection,mul(view,mul(model,float4(p,1))));
                }
                """
                Fragment = """
                float4 main() : SV_Target { return RuneObjectId() == ExpectedId ? Tint : float4(1,0,1,1); }
                """
            }
            Pass "Inspect"
            {
                Order 10
                Target "Result"
                InputColor "Scene"
                InputDepth "Scene"
                Draw Fullscreen
                DepthTest Off
                DepthWrite Off
                Fragment = """
                float4 main(float2 uv : TEXCOORD0) : SV_Target
                { float4 c = RuneSampleColor(uv); return float4(RuneSampleDepth(uv),c.r,c.g,1); }
                """
            }
        }
        """";

    internal static void Equivalence(string compilerPath)
    {
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { ForgeValidationOutput.Write(message); if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            var device = Environment.GetEnvironmentVariable("IGDRASIL_TEST_VULKAN_DEVICE");
            using var context = string.IsNullOrWhiteSpace(device) ? ForgeContext.CreateVulkan(true) : ForgeContext.CreateVulkan(device,true);
            using var window = context.OpenWindow(new() { Width = 64, Height = 48, Title = "Scene execution equivalence" });
            using var mesh = context.CreateMesh([
                new ForgeVertex(new(-.6f,-.6f,0),new(0,0),new(0,0,1)),
                new ForgeVertex(new(.6f,-.6f,0),new(1,0),new(0,0,1)),
                new ForgeVertex(new(0,.6f,0),new(.5f,1),new(0,0,1))],[0u,1u,2u]);
            var definition = RuneShaderDefinition.Parse(Source);
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compilerPath);
            using var material = context.CreateMaterial(compiler.Compile(definition,"Geometry"));
            using var inspect = context.CreateMaterial(compiler.Compile(definition,"Inspect"));
            using var white = context.CreateTexture(1,1,[255,255,255,255],false);
            material.SetTexture(white);
            using var triangle = context.CreateMesh([
                new ForgeVertex(new(-1,-1,0),new(0,0),new(0,0,1)),
                new ForgeVertex(new(3,-1,0),new(2,0),new(0,0,1)),
                new ForgeVertex(new(-1,3,0),new(0,2),new(0,0,1))],[0u,1u,2u]);
            using var pipeline = context.CreateRenderPipeline(definition,compiler);
            using var scene = context.CreateRenderTarget(new(64,48));
            using var result = context.CreateRenderTarget(new(64,48) { DepthFormat = ForgeRenderTargetDepthFormat.None });
            using var color = scene.GetColorTexture(); using var depth = scene.GetDepthTexture();
            inspect.SetTexture(color); inspect.SetDepthTexture(depth);
            var entity = Guid.NewGuid();
            var view = new ForgeView { View = new(1,0,0,-.08f, 0,1,0,.03f, 0,0,1,-.15f, 0,0,0,1), ClearColor = new(0,0,0,1) };
            void Draw(ForgeFrame frame, ForgeMaterial drawMaterial, int? only = null)
            {
                for (var index = only ?? 0; index < (only.HasValue ? only.Value+1 : 2); index++)
                {
                    frame.SetObjectIdentity(entity,index,ForgeObjectIdMode.EntityMesh);
                    drawMaterial.SetUInt("ExpectedId",frame.ObjectId);
                    drawMaterial.SetVector("Tint",index == 0 ? new IgdrasilEngine.Engine.Mathematics.Vectors.FVector4(1,0,0,1) : new(0,1,0,1));
                    frame.Draw(mesh,drawMaterial,new FMatrix4x4(1,0,0,index == 0 ? -.25f : .25f, 0,1,0,0, 0,0,1,index == 0 ? -2 : -1.5f, 0,0,0,1));
                }
            }
            using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No direct frame."))
            {
                frame.SetView(view); frame.BeginPass(scene); Draw(frame,material); frame.EndPass();
                frame.BeginPass(result); frame.SetObjectId(0); frame.Draw(triangle,inspect); frame.EndPass(); frame.Present();
            }
            var expected = result.ReadColorRgba8();
            using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No pipeline frame."))
            {
                pipeline.Execute(frame,64,48,pass => Draw(pass.Frame,pass.Material),view:view); frame.Present();
            }
            var actual = pipeline.ReadColorRgba8("Result");
            if (actual.Length != expected.Length || actual.Where((value,index) => Math.Abs(value-expected[index]) > 1).Any())
                throw new InvalidOperationException("Direct/pipeline geometry, depth, transform or identity mismatch.");
            if (!Enumerable.Range(0,actual.Length/4).Any(pixel => actual[pixel*4+1] == 255) ||
                !Enumerable.Range(0,actual.Length/4).Any(pixel => actual[pixel*4+2] == 255))
                throw new InvalidOperationException("Both independently transformed objects must be visible.");
            var geometry = definition.Passes[0];
            var single = new RuneShaderDefinition("Single",definition.Properties,definition.Bindings,
                [new(geometry.Name,geometry.Stages,geometry.RenderState,geometry.Execution! with { Target = "Window" })]);
            using var first = context.CreateRenderPipeline(single,compiler);
            using var second = context.CreateRenderPipeline(single,compiler);
            foreach (var reverse in new[] { false,true })
            {
                var schedule = new ForgeRenderSchedule();
                var a = new ForgeRenderSubmission("A",first,[pass => Draw(pass.Frame,pass.Material,0)]) { WindowTarget = scene };
                var b = new ForgeRenderSubmission("B",second,[pass => Draw(pass.Frame,pass.Material,1)]) { WindowTarget = scene };
                schedule.Submit(reverse ? b : a); schedule.Submit(reverse ? a : b);
                var count = 0; schedule.PassExecuted += _ => count++;
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No composed frame.");
                if (frame.Size.Width == 0 || frame.Size.Height == 0) throw new InvalidOperationException("Acquired frame dimensions must be positive.");
                schedule.Execute(frame,64,48,view);
                frame.BeginPass(result); frame.Draw(triangle,inspect); frame.EndPass(); frame.Present();
                var composed = result.ReadColorRgba8();
                if (count != 2 || composed.Where((value,index) => Math.Abs(value-expected[index]) > 1).Any())
                    throw new InvalidOperationException("Different pipelines did not accumulate compatible geometry deterministically.");
            }
            var objectDefinition = new RuneShaderDefinition("ObjectEffects",definition.Properties,definition.Bindings,
                definition.Passes.Select(pass => pass.Name == "Inspect" ? new IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPassDefinition(
                    pass.Name,pass.Stages,pass.RenderState,pass.Execution! with { Scope = IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPassScope.Object }) : pass),
                definition.RenderTargets);
            using (var objectPipeline = context.CreateRenderPipeline(objectDefinition,compiler))
            using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No object-scoped frame."))
            {
                var objectSchedule = new ForgeRenderSchedule();
                objectSchedule.Submit(new("Objects",objectPipeline,[pass => Draw(pass.Frame,pass.Material,0),pass => Draw(pass.Frame,pass.Material,1)]));
                var inspectCount = 0; objectSchedule.PassExecuted += key => { if (key == "Objects/Inspect") inspectCount++; };
                objectSchedule.Execute(frame,64,48,view); frame.Present();
                if (inspectCount != 2) throw new InvalidOperationException("Explicit Object scope must run fullscreen once per object.");
            }
            var imported = new IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderRenderTargetDefinition("Scene",[ForgeRenderTargetColorFormat.Rgba8]) { External = true };
            RuneShaderDefinition Shared(string name, bool load) => new(name,definition.Properties,definition.Bindings,
                [new(geometry.Name,geometry.Stages,geometry.RenderState,geometry.Execution! with {
                    Order = load ? 10 : 0, After = load ? "A/Geometry" : null,
                    ColorLoad = load ? ForgeAttachmentLoadOperation.Load : ForgeAttachmentLoadOperation.Clear,
                    DepthLoad = load ? ForgeAttachmentLoadOperation.Load : ForgeAttachmentLoadOperation.Clear,
                    StencilLoad = load ? ForgeAttachmentLoadOperation.Load : ForgeAttachmentLoadOperation.Clear })],[imported]);
            using var sharedA = context.CreateRenderPipeline(Shared("SharedA",false),compiler);
            using var sharedB = context.CreateRenderPipeline(Shared("SharedB",true),compiler);
            var inspectPass = definition.Passes[1];
            var effectDefinition = new RuneShaderDefinition("IndependentInspect",definition.Properties,definition.Bindings,
                [new(inspectPass.Name,inspectPass.Stages,inspectPass.RenderState,inspectPass.Execution! with { Order = -100 })],
                [imported,definition.RenderTargets[1]]);
            using var effect = context.CreateRenderPipeline(effectDefinition,compiler);
            foreach (var size in new[] { (64u,48u),(48u,64u),(48u,64u) })
            {
                using var shared = context.CreateRenderTarget(new(size.Item1,size.Item2));
                var bindings = new Dictionary<string,ForgeRenderTarget> { ["Scene"] = shared };
                var scheduled = new ForgeRenderSchedule();
                scheduled.Submit(new("Effect",effect,[]) { Targets = bindings });
                scheduled.Submit(new("B",sharedB,[pass => Draw(pass.Frame,pass.Material,1)]) { Targets = bindings });
                scheduled.Submit(new("A",sharedA,[pass => Draw(pass.Frame,pass.Material,0)]) { Targets = bindings });
                var executionOrder = new List<string>(); scheduled.PassExecuted += executionOrder.Add;
                using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No shared frame."))
                { scheduled.Execute(frame,size.Item1,size.Item2,view); frame.Present(); }
                if (!executionOrder.SequenceEqual(new[] { "A/Geometry","B/Geometry","Effect/Inspect" }))
                    throw new InvalidOperationException("Resource dependencies must override effect priority and submission order.");
                var pixels = effect.ReadColorRgba8("Result");
                if (pixels.Length != size.Item1*size.Item2*4 ||
                    !Enumerable.Range(0,pixels.Length/4).Any(pixel => pixels[pixel*4+1] == 255) ||
                    !Enumerable.Range(0,pixels.Length/4).Any(pixel => pixels[pixel*4+2] == 255))
                    throw new InvalidOperationException("Shared color/depth Load or resize lost an opaque object.");
                if (size == (64u,48u) && pixels.Where((value,index) => Math.Abs(value-expected[index]) > 1).Any())
                    throw new InvalidOperationException("Shared color/depth differs from reference.");
            }
            effect.Dispose(); sharedA.Dispose(); sharedB.Dispose();
            if (scene.IsDisposed) throw new InvalidOperationException("Pipeline disposed a caller-owned target.");
            using var borrowed = context.CreateRenderTarget(new(32,16));
            using var temporary = context.CreateRenderPipeline(Shared("BorrowedLifetime",false),compiler);
            using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No borrowed lifetime frame."))
            {
                var invalidRejected = false;
                try { temporary.ExecuteWithTargets(frame,32,16,null,pass => Draw(pass.Frame,pass.Material)); }
                catch (ArgumentException) { invalidRejected = true; }
                if (!invalidRejected) throw new InvalidOperationException("Missing imports must fail before recording.");
                temporary.ExecuteWithTargets(frame,32,16,new Dictionary<string,ForgeRenderTarget> { ["Scene"] = borrowed },
                    pass => Draw(pass.Frame,pass.Material));
                temporary.Dispose();
                if (borrowed.IsDisposed) throw new InvalidOperationException("A pipeline must not dispose its imported target.");
                frame.Present();
            }
        }
        finally { ForgeLogging.SetCallback(null); }
        if (!errors.IsEmpty) throw new InvalidOperationException(string.Join("\n",errors.Distinct()));
    }
}
