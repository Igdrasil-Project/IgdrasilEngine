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

[TestFixture, NonParallelizable]
public class ForgeAttachmentIntegrationTests
{
    [TestCase(1u), TestCase(4u)]
    public void MixedFormatsNamedInputsAndMissingOutputsFollowTheVisibleSurface(uint samples)
    {
        Run((context,window,compiler) =>
        {
            using var mesh = Quad(context);
            using var left = context.CreateMesh([
                new(new(-1,-1,0),new(0,0),new(0,0,1)), new(new(0,-1,0),new(1,0),new(0,0,1)),
                new(new(0,1,0),new(1,1),new(0,0,1)), new(new(-1,1,0),new(0,1),new(0,0,1))],[0u,1,2,0,2,3]);
            using var target = context.CreateRenderTarget(new(16,16) { ColorFormats = [ForgeRenderTargetColorFormat.Rgba8,ForgeRenderTargetColorFormat.Rgba16Float,ForgeRenderTargetColorFormat.Rgba8,ForgeRenderTargetColorFormat.R32Uint], ColorNames = ["Color","Normal","Material","UserEnergy"], Samples = samples });
            using var far = context.CreateMaterial(Geometry(true,.7f),compiler);
            using var near = context.CreateMaterial(Geometry(false,.2f),compiler);
            using var white = context.CreateTexture(1,1,[255,255,255,255],false); far.SetTexture(white); near.SetTexture(white);
            using var normalReader = context.CreateRenderPipeline(Read("Normal","SampleLevel(uv,0)",false,samples),compiler);
            using var integerReader = context.CreateRenderPipeline(Read("UserEnergy","Load(int3(uint2(uv*16),0))",true,samples),compiler);
            using var computeReader = context.CreateRenderPipeline(ComputeRead(samples),compiler);
            using var absentReader = context.CreateRenderPipeline(Read("AbsentUInt","Load(int3(0,0,0))",true,samples),compiler);
            using var retained = target.GetColorTexture("Normal");
            for (var order = 0; order < 2; order++)
            {
                window.Update(); using var frame = window.BeginFrame()!;
                frame.BeginPass(target);
                if (order == 0) { frame.Draw(mesh,far); frame.Draw(left,near); }
                else { frame.Draw(left,near); frame.Draw(mesh,far); }
                frame.EndPass();
                normalReader.ExecuteWithTargets(frame,16,16,new Dictionary<string,ForgeRenderTarget> { ["Source"] = target });
                integerReader.ExecuteWithTargets(frame,16,16,new Dictionary<string,ForgeRenderTarget> { ["Source"] = target });
                computeReader.ExecuteWithTargets(frame,16,16,new Dictionary<string,ForgeRenderTarget> { ["Source"] = target });
                absentReader.ExecuteWithTargets(frame,16,16,new Dictionary<string,ForgeRenderTarget> { ["Source"] = target });
                frame.Present();
                Pixel(computeReader.ReadColorRgba8("Result"),4,8,0,0,0,0);
                Pixel(computeReader.ReadColorRgba8("Result"),12,8,64,128,191,255);
                Pixel(computeReader.ReadColorRgba8("Copy"),12,8,64,128,191,255);
                Pixel(absentReader.ReadColorRgba8("Result"),12,8,0,0,0,255);
                var color = target.ReadColorRgba8(); var material = target.ReadColorRgba8(2);
                var normal = normalReader.ReadColorRgba8("Result"); var integers = target.ReadColorUint32(3);
                Pixel(color,4,8,255,0,0,255); Pixel(color,12,8,51,102,153,255);
                Pixel(normal,4,8,0,0,0,0); Pixel(normal,12,8,64,128,191,255);
                Pixel(material,4,8,0,0,0,0); Pixel(material,12,8,26,51,77,255);
                Assert.That(integers[8*16+4],Is.Zero); Assert.That(integers[8*16+12],Is.EqualTo(0xABCDEF12u));
                Pixel(integerReader.ReadColorRgba8("Result"),4,8,0,0,0,255);
                Pixel(integerReader.ReadColorRgba8("Result"),12,8,255,0,0,255);
            }
            var blendedDefinition = RuneShaderDefinition.Parse(Geometry(false,.2f).ToString().Replace("float4(1,0,0,1)","float4(.5,0,0,.5)",StringComparison.Ordinal));
            var blendedDescription = compiler.Compile(blendedDefinition);
            using var blended = context.CreateMaterial(blendedDescription with { Options=(blendedDescription.Options ?? new()) with { PremultipliedAlphaBlend=true } });
            blended.SetTexture(white);
            window.Update(); using (var frame = window.BeginFrame()!)
            {
                frame.BeginPass(target); frame.Draw(mesh,far); frame.Draw(left,blended); frame.EndPass();
                normalReader.ExecuteWithTargets(frame,16,16,new Dictionary<string,ForgeRenderTarget> { ["Source"] = target }); frame.Present();
            }
            Pixel(target.ReadColorRgba8(),4,8,153,51,77,255);
            Pixel(normalReader.ReadColorRgba8("Result"),4,8,0,0,0,0);
            Assert.That(target.ReadColorUint32(3)[8*16+4],Is.Zero);
            window.Update(); using (var frame = window.BeginFrame()!)
            {
                frame.BeginPass(target,new() { ColorAttachments = [new(){ClearColor=new(.1f,.2f,.3f,1)},new(){ClearColor=new(.5f,.25f,.75f,1)},new(){Store=ForgeAttachmentStoreOperation.DontCare},new(){ClearUintX=0xFFFF1234}] });
                frame.EndPass(); frame.Present();
            }
            Assert.That(target.ReadColorUint32(3).All(value => value == 0xFFFF1234u),Is.True);
            Pixel(target.ReadColorRgba8(),8,8,26,51,77,255);
            using var alias = retained.WithSampler(new() { Filter=ForgeSamplerFilter.Nearest });
            using var feedback = context.CreateMaterial(Read("Normal","SampleLevel(uv,0)",false,samples),compiler);
            feedback.SetTexture(white); feedback.Parameters.SetTexture("Data",alias);
            window.Update(); using (var frame = window.BeginFrame()!)
            {
                frame.BeginPass(target); frame.Draw(mesh,feedback); frame.EndPass();
                Assert.That((Action)frame.Present,Throws.TypeOf<ForgeException>().With.Message.Contains("own attachments"));
            }
            Console.WriteLine($"ATTACHMENTS_MRT_MIXED_OCCLUSION_CUSTOM_CLEAR_PASS samples={samples}");
        });
    }

    [Test]
    public void CameraResourcesSurviveTwoEffectsOptionalInputsAndResize()
    {
        Run((context,window,compiler) =>
        {
            using var mesh = Quad(context);
            using var geometry = context.CreateRenderPipeline(Geometry(true,.5f),compiler);
            using var minimal = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Geometry(false,.5f).ToString().Replace("float4(1,0,0,1)","float4(.2,.4,.6,1)",StringComparison.Ordinal)),compiler);
            using var effect = context.CreateRenderPipeline(Effect(),compiler);
            using var second = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Effect().ToString().Replace("InputTexture Normals \"Scene\" Normal Optional HasNormals Sampler Nearest ClampToEdge ClampToEdge","",StringComparison.Ordinal)),compiler);
            using var nearPipeline = context.CreateRenderPipeline(Geometry(false,.2f),compiler);
            using var leftMesh = context.CreateMesh([
                new(new(-1,-1,0),new(0,0),new(0,0,1)),new(new(0,-1,0),new(1,0),new(0,0,1)),
                new(new(0,1,0),new(1,1),new(0,0,1)),new(new(-1,1,0),new(0,1),new(0,0,1))],[0u,1,2,0,2,3]);
            using var renderer = new SceneRenderer();
            var scene = new Scene(); var cameraEntity = new Entity(); cameraEntity.AddComponent(new FTransform3D());
            var camera = new SceneCamera { BackgroundColor = new(0,0,0,1) };
            camera.PostProcessing.Add(effect);
            var registration = new ScenePostEffect(second); registration.TextureInputs.Add("Normals",new("Scene","Normal","HasNormals"));
            camera.PostProcessing.Add(registration); cameraEntity.AddComponent(camera); scene.Entities.Add(cameraEntity);
            var entity = new Entity(); entity.AddComponent(new FTransform3D()); var geometryRenderer = new MeshRenderer { Mesh=mesh, Pipeline=geometry }; entity.AddComponent(geometryRenderer); scene.Entities.Add(entity);
            var foreground = new Entity(); foreground.AddComponent(new FTransform3D()); foreground.AddComponent(new MeshRenderer { Mesh=leftMesh, Pipeline=nearPipeline }); scene.Entities.Add(foreground);
            foreach (var size in new[] {16u,24u})
            foreach (var present in new[] {true,false})
            {
                camera.SceneAttachments.Clear(); geometryRenderer.Pipeline = present ? geometry : minimal;
                if (present) camera.SceneAttachments.AddRange([new(){Name="Normal",Format=ForgeRenderTargetColorFormat.Rgba16Float},new(){Name="Material"},new(){Name="UserEnergy",Format=ForgeRenderTargetColorFormat.R32Uint}]);
                using var output = context.CreateRenderTarget(new(size,size));
                window.Update(); using (var frame = window.BeginFrame()!) { renderer.Draw(scene,frame,output); frame.Present(); }
                // Both effects add the ORIGINAL normal.x; Previous supplies only the evolving color.
                Pixel(output.ReadColorRgba8(),size/2,size/2,present?179:51,102,153,255,size);
                Pixel(output.ReadColorRgba8(),size/4,size/2,255,0,0,255,size);
                Assert.That(renderer.SceneSize,Is.EqualTo((size,size)));
                if (present) { using var texture=renderer.GetSceneColorTexture("Normal"); Assert.That(texture.ColorFormat,Is.EqualTo(ForgeRenderTargetColorFormat.Rgba16Float)); }
            }
            geometryRenderer.Pipeline=geometry;
            camera.SceneAttachments.Clear(); camera.SceneAttachments.AddRange([new(){Name="Normal",Format=ForgeRenderTargetColorFormat.Rgba16Float},new(){Name="Material"},new(){Name="UserEnergy",Format=ForgeRenderTargetColorFormat.R32Uint}]);
            ForgeRenderTarget? last = null;
            try
            {
                for (uint index=0; index<6; index++)
                {
                    var next = context.CreateRenderTarget(new(32+index*4,24));
                    window.Update(); using (var frame = window.BeginFrame()!) { renderer.Draw(scene,frame,next); frame.Present(); }
                    last?.Dispose(); last=next;
                }
                Pixel(last!.ReadColorRgba8(),last.Options.Width*3/4,12,179,102,153,255,last.Options.Width);
            }
            finally { last?.Dispose(); }
            var basis = Effect(); var pass = basis.Passes[0];
            var badStoreDefinition = new RuneShaderDefinition("DiscardedEffect",basis.Properties,basis.Bindings,
                [new(pass.Name,pass.Stages,pass.RenderState,pass.Execution! with { ColorAttachments=[new(){Store=ForgeAttachmentStoreOperation.DontCare}] })],basis.RenderTargets);
            using var badStore = context.CreateRenderPipeline(badStoreDefinition,compiler);
            camera.PostProcessing.Clear(); camera.PostProcessing.Add(badStore);
            window.Update(); using (var frame = window.BeginFrame()!)
                Assert.That((Action)(() => { renderer.Draw(scene,frame); }),Throws.InvalidOperationException.With.Message.Contains("Store"));
            var readOutput = pass.Execution! with { Target="Working",TextureInputs=[new(){Property="Normals",Target="Output",Attachment="0",Availability="HasNormals"}] };
            var final = pass.Execution! with { InputColor="Working",TextureInputs=[],Order=1,After="ReadOutput" };
            var badReadDefinition = new RuneShaderDefinition("ReadOutputEffect",basis.Properties,basis.Bindings,
                [new("ReadOutput",pass.Stages,pass.RenderState,readOutput),new("Final",pass.Stages,pass.RenderState,final)],
                [..basis.RenderTargets,new ShaderRenderTargetDefinition("Working",[ForgeRenderTargetColorFormat.Rgba8],ForgeRenderTargetDepthFormat.None)]);
            using var badRead = context.CreateRenderPipeline(badReadDefinition,compiler);
            camera.PostProcessing.Clear(); camera.PostProcessing.Add(badRead);
            window.Update(); using (var frame = window.BeginFrame()!)
                Assert.That((Action)(() => { renderer.Draw(scene,frame); }),Throws.InvalidOperationException.With.Message.Contains("Output cannot be sampled"));
            Console.WriteLine("ATTACHMENTS_CAMERA_OPTIONAL_CHAIN_RESIZE_PASS");
        });
    }

    [Test]
    public void SeparateWorkbenchDiagnosticSceneRendersBothAttachmentModes()
    {
        var folder = Environment.GetEnvironmentVariable("IGDRASIL_TEST_WORKBENCH");
        if (string.IsNullOrWhiteSpace(folder)) Assert.Ignore("Set IGDRASIL_TEST_WORKBENCH to validate the separate Workbench example.");
        Run((context,window,compiler) =>
        {
            using var assets = new ForgeAssetCache(); assets.RegisterMesh("Meshes/Sphere",Quad(context));
            var assembly = System.Reflection.Assembly.LoadFrom(Path.Combine(folder!,"bin","Release","net8.0","RenderWorkbench.dll"));
            var type = assembly.GetType("RenderWorkshop.AttachmentTestScene",true)!;
            using var example = (IDisposable)Activator.CreateInstance(type,context,assets,compiler,Path.Combine(folder!,"Shaders"))!;
            var scene = (Scene)type.GetProperty("Scene")!.GetValue(example)!;
            using var renderer = new SceneRenderer();
            foreach (var enabled in new[] {true,false,true})
            {
                type.GetMethod("SetGeometryAttributes")!.Invoke(example,[enabled]);
                using var output = context.CreateRenderTarget(new(32,32));
                window.Update(); using (var frame = window.BeginFrame()!) { renderer.Draw(scene,frame,output); frame.Present(); }
                Pixel(output.ReadColorRgba8(),16,16,enabled?148:64,enabled?148:102,enabled?255:153,255,32);
            }
            Console.WriteLine("ATTACHMENTS_WORKBENCH_DIAGNOSTIC_BOTH_MODES_PASS");
        });
    }

    internal static RuneShaderDefinition Geometry(bool multiple, float depth) => RuneShaderDefinition.Parse($$""""
        Shader "AttachmentGeometry"
        {
            Pass "Geometry"
            {
                Vertex = """
                float4 main(float3 p : POSITION) : SV_Position { return float4(p.xy, {{depth.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, 1); }
                """
                Fragment = """
                {{(multiple ? "struct Output { float4 color : SV_Target0; float4 normal : SV_Target1; float4 material : SV_Target2; uint energy : SV_Target3; }; Output main() { Output o; o.color=float4(.2,.4,.6,1); o.normal=float4(.25,.5,.75,1); o.material=float4(.1,.2,.3,1); o.energy=0xABCDEF12u; return o; }" : "float4 main() : SV_Target { return float4(1,0,0,1); }")}}
                """
            }
        }
        """");

    private static RuneShaderDefinition Read(string attachment,string sample,bool integer,uint samples) => RuneShaderDefinition.Parse($$""""
        Shader "AttachmentRead"
        {
            Properties
            {
                {{(integer?"UIntTexture2D":"Texture2D")}} Data = "black"
            }
            RenderTarget "Source"
            {
                External On
                Samples {{samples}}
                ColorFormats Rgba8
                ColorNames Color
            }
            RenderTarget "Result"
            {
                DepthFormat None
            }
            Pass "Read"
            {
                Draw Fullscreen
                Target "Result"
                InputTexture Data "Source" {{attachment}} Optional HasData Sampler Nearest ClampToEdge ClampToEdge
                DepthTest Off
                DepthWrite Off
                Fragment = """
                float4 main(float2 uv : TEXCOORD0) : SV_Target { return {{(integer?$"float4(Data.{sample}.x == 0xABCDEF12u ? 1 : 0,0,0,1)":$"Data.{sample}")}}; }
                """
            }
        }
        """".Replace("Data = \"black\"","Data = \"black\"\n Bool HasData = false",StringComparison.Ordinal));

    private static RuneShaderDefinition ComputeRead(uint samples) => RuneShaderDefinition.Parse($$""""
        Shader "ComputeAttachmentRead"
        {
            Properties
            {
                Texture2D Data = "black"
                Bool HasData = false
            }
            RenderTarget "Source"
            {
                External On
                ColorFormats Rgba8
                ColorNames Color
                Samples {{samples}}
            }
            RenderTarget "Result"
            {
                Storage On
                DepthFormat None
            }
            RenderTarget "Copy"
            {
                DepthFormat None
            }
            Pass "Compute"
            {
                Draw Compute
                Target "Result"
                InputTexture Data "Source" Normal Optional HasData
                Compute = """
                void main(uint3 id : SV_DispatchThreadID) { RuneStore(id.xy,HasData ? Data.Load(int3(id.xy,0)) : float4(1,0,1,1)); }
                """
            }
            Pass "SampleCompute"
            {
                After "Compute"
                Draw Fullscreen
                Target "Copy"
                InputTexture Data "Result" 0
                DepthTest Off
                DepthWrite Off
                Fragment = """
                float4 main(float2 uv : TEXCOORD0) : SV_Target { return Data.SampleLevel(uv,0); }
                """
            }
        }
        """");

    private static RuneShaderDefinition Effect() => RuneShaderDefinition.Parse(""""
        Shader "AttachmentEffect"
        {
            Properties
            {
                Texture2D Normals = "black"
                Bool HasNormals = false
            }
            RenderTarget "Scene"
            {
                External On
                ColorFormats Rgba8
                ColorNames Color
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
            Pass "Apply"
            {
                Draw Fullscreen
                Scope Scene
                Target "Output"
                InputColor "Previous"
                InputTexture Normals "Scene" Normal Optional HasNormals Sampler Nearest ClampToEdge ClampToEdge
                DepthTest Off
                DepthWrite Off
                Fragment = """
                float4 main(float2 uv : TEXCOORD0) : SV_Target { float4 c=RuneSampleColor(uv); if (HasNormals && any(RuneTextureSize(Normals) != RuneColorSize())) return float4(1,0,1,1); c.r += HasNormals ? Normals.SampleLevel(uv,0).x : Normals.Load(int3(0,0,0)).x; return c; }
                """
            }
        }
        """");

    private static ForgeMesh Quad(ForgeContext context) => context.CreateMesh([
        new(new(-1,-1,0),new(0,0),new(0,0,1)),new(new(3,-1,0),new(2,0),new(0,0,1)),new(new(-1,3,0),new(0,2),new(0,0,1))],[0u,1,2]);
    private static void Pixel(byte[] data,uint x,uint y,int r,int g,int b,int a,uint width=16)
    {
        var index=checked((int)((y*width+x)*4));
        var expected=new[]{r,g,b,a};
        for(var channel=0;channel<4;channel++) Assert.That((int)data[index+channel],Is.EqualTo(expected[channel]).Within(1),$"Pixel {x},{y}, channel {channel}");
    }
    private static void Run(Action<ForgeContext,ForgeWindow,ForgeMaterialCompiler> test)
    {
        var compiler=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(compiler)) Assert.Ignore("Set IGDRASIL_TEST_SLANGC for this Vulkan rendering regression.");
        var errors=new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message=>{ ForgeValidationOutput.Write(message); if(message.Level>=ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            var device=Environment.GetEnvironmentVariable("IGDRASIL_TEST_VULKAN_DEVICE");
            using var context=string.IsNullOrWhiteSpace(device)?ForgeContext.CreateVulkan(true):ForgeContext.CreateVulkan(device,true);
            using var window=context.OpenWindow(new(){Width=64,Height=64,Title="Generalized attachment regression"});
            test(context,window,VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compiler!));
        }
        finally { ForgeLogging.SetCallback(null); }
        Assert.That(errors,Is.Empty,string.Join("\n",errors));
    }
}
