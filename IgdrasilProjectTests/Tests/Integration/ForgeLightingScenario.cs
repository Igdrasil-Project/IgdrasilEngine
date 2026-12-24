using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;
using IgdrasilEngine.Engine.Rendering;
using IgdrasilEngine.Engine.Rendering.Components;
using IgdrasilEngine.Engine.SceneManagement;
using IgdrasilEngine.Engine.Transformables;

namespace IgdrasilProjectTests.Tests.Integration;

internal static class ForgeLightingScenario
{
    internal const string ComputeSource = """"
        Shader "SceneLightingComputeDiagnostic"
        {
            RenderTarget "Output"
            {
                ColorFormats Rgba8
                DepthFormat None
                Storage On
            }
            Pass "Compute"
            {
                Target "Output"
                Draw Compute
                Compute = """
                void main(uint3 id : SV_DispatchThreadID)
                {
                    float green=RuneLightCount == 0 ? 0 : RuneLights[0].colorIntensity.g;
                    RuneStore(id.xy,float4(RuneLightCount/64.0,green,RuneCameraPosition.x/16.0,RuneAmbientIntensity));
                }
                """
            }
        }
        """";
    // Data visualization only: deliberately contains no lighting equations or production BRDF.
    internal const string Source = """"
        Shader "SceneLightingDiagnostic"
        {
            Properties
            {
                UInt Mode = 0
                UInt LightIndex = 0
                Vector4 Tint = (1,1,1,1)
                Float NormalStrength = 1
                Float RoughnessFactor = 1
                Float MetallicFactor = 1
                Float OcclusionStrength = 1
                Float EmissionIntensity = 1
                Texture2D Albedo = "white"
                Texture2D Normal = "normal"
                Texture2D Roughness = "white"
                Texture2D Metallic = "black"
                Texture2D Occlusion = "white"
                Texture2D Emission = "black"
            }
            Pass "Diagnostic"
            {
                DepthTest Off
                DepthWrite Off
                Vertex = """
                [[vk::binding(0,0)]] cbuffer Model { float4 ModelColumns[4]; };
                struct Out { float4 position : SV_Position; float3 origin : TEXCOORD0; };
                Out main(float3 p : POSITION)
                {
                    Out o; o.position=float4(p.xy,0,1);
                    o.origin=mul(transpose(float4x4(ModelColumns[0],ModelColumns[1],ModelColumns[2],ModelColumns[3])),float4(0,0,0,1)).xyz;
                    return o;
                }
                """
                Fragment = """
                float4 main(float3 origin : TEXCOORD0) : SV_Target
                {
                    if (Mode == 0)
                    {
                        if (RuneLightCount == 0) return float4(0,0,RuneAmbientColor.r*RuneAmbientIntensity,1);
                        RuneLightData light=RuneLights[min(LightIndex,RuneLightCount-1)];
                        return float4(RuneLightCount/64.0,light.positionRange.x/32.0,light.colorIntensity.r*light.colorIntensity.w/16.0,1);
                    }
                    if (Mode == 1)
                    {
                        RuneLightData light=RuneLights[LightIndex];
                        return float4(light.directionType.xyz*0.5+0.5,light.directionType.w/2.0);
                    }
                    if (Mode == 2)
                    {
                        RuneLightData light=RuneLights[LightIndex];
                        return float4(light.parameters.xy,light.positionRange.w/32.0,1);
                    }
                    if (Mode == 3)
                    {
                        float4x4 identity=mul(RuneView,RuneInverseView);
                        bool valid=abs(identity[0][0]-1)<0.001 && abs(identity[1][1]-1)<0.001 && abs(identity[2][2]-1)<0.001 && abs(identity[0][3])<0.001;
                        valid=valid && length(RuneInverseView[0].xyz)>0 && abs(RuneInverseProjection[0][0]*RuneProjection[0][0]-1)<0.001;
                        return valid ? float4(RuneCameraPosition/16.0,1) : float4(1,0,1,1);
                    }
                    if (Mode == 4)
                    {
                        bool valid=length(RuneLights[0].positionRange.xyz-origin)<0.001 && abs(RuneCameraPosition.x-4)<0.001;
                        return valid ? float4(0,1,0,1) : float4(1,0,0,1);
                    }
                    if (Mode == 5) return Albedo.SampleLevel(float2(0.5),0);
                    if (Mode == 6) return Normal.SampleLevel(float2(0.5),0);
                    if (Mode == 7) return Roughness.SampleLevel(float2(0.5),0);
                    if (Mode == 8) return Metallic.SampleLevel(float2(0.5),0);
                    if (Mode == 9) return Occlusion.SampleLevel(float2(0.5),0);
                    if (Mode == 10) return Emission.SampleLevel(float2(0.5),0);
                    if (Mode == 11) return float4(2.5,4,8,1);
                    if (Mode == 12) return float4(Albedo.SampleLevel(float2(0.5),0).rgb/8,1);
                    if (Mode == 13) return Tint*float4(RoughnessFactor,MetallicFactor,NormalStrength,1);
                    if (Mode == 15)
                    {
                        bool valid=length(RuneLights[0].positionRange.xyz-origin)<0.001 && length(RuneCameraPosition)<0.001;
                        return valid ? float4(0,1,0,1) : float4(1,0,0,1);
                    }
                    if (Mode == 16) return float4(RuneLights[LightIndex].positionRange.xyz/32,1);
                    if (Mode == 17) { RuneLightData light=RuneLights[LightIndex]; return float4(light.colorIntensity.rgb,light.colorIntensity.w/16); }
                    bool types=RuneLightDirectional == 0u && RuneLightPoint == 1u && RuneLightSpot == 2u;
                    return types ? float4(RuneAmbientColor*RuneAmbientIntensity,1) : float4(1,0,1,1);
                }
                """
            }
        }
        """";

    internal static void Run(string compilerPath)
    {
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { ForgeValidationOutput.Write(message); if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try { RunCore(compilerPath); }
        finally { ForgeLogging.SetCallback(null); }
        if (!errors.IsEmpty) throw new InvalidOperationException("Lighting Vulkan validation errors:\n" + string.Join("\n",errors.Distinct().Take(8)));
    }

    private static void RunCore(string compilerPath)
    {
        var device = Environment.GetEnvironmentVariable("IGDRASIL_TEST_VULKAN_DEVICE");
        using var context = string.IsNullOrWhiteSpace(device) ? ForgeContext.CreateVulkan(true) : ForgeContext.CreateVulkan(device,true);
        using var window = context.OpenWindow(new() { Width = 64, Height = 48, Title = "Scene lighting resources" });
        var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compilerPath);
        var description = compiler.Compile(RuneShaderDefinition.Parse(Source));
        using var material = context.CreateMaterial(description);
        using var other = context.CreateMaterial(description);
        using var mesh = context.CreateMesh([
            new ForgeVertex(new(-1,-1,0),new(0,0),new(0,0,1)), new ForgeVertex(new(3,-1,0),new(2,0),new(0,0,1)),
            new ForgeVertex(new(-1,3,0),new(0,2),new(0,0,1))],[0u,1u,2u]);
        using var target = Target(); using var second = Target();
        var ambient = new FVector3(.2f,.4f,.6f);
        foreach (var count in new[] { 0,1,3,33,1,0,17 })
        {
            var lights = Enumerable.Range(0,count).Select(index => Point(index%20+1,index%4+1)).ToArray();
            material.SetUInt("Mode",0); material.SetUInt("LightIndex",(uint)Math.Max(count-1,0));
            using (var frame = Next()) { frame.SetLighting(lights,ambient,.5f); Draw(frame,material,target); frame.Present(); }
            var last = count == 0 ? default : lights[^1];
            Check(target,count/64f,count == 0 ? 0 : last.PositionRange.X/32,count == 0 ? .1f : last.ColorIntensity.X*last.ColorIntensity.W/16,1);
        }
        var entries = new[]
        {
            new ForgeLightData { DirectionType=new(0,0,-1,0), ColorIntensity=new(.25f,.5f,.75f,2) },
            Point(5,3),
            new ForgeLightData { PositionRange=new(3,4,5,12), DirectionType=new(0,-1,0,2), ColorIntensity=new(.1f,.2f,.3f,4), Parameters=new(MathF.Cos(.2f),MathF.Cos(.6f),0,0) }
        };
        for (uint index=0;index<3;++index)
        {
            material.SetUInt("Mode",1); material.SetUInt("LightIndex",index);
            using (var frame=Next()) { frame.SetLighting(entries,ambient,.5f); Draw(frame,material,target); frame.Present(); }
            var d=entries[index].DirectionType; Check(target,d.X*.5f+.5f,d.Y*.5f+.5f,d.Z*.5f+.5f,d.W/2);
        }
        material.SetUInt("Mode",2); material.SetUInt("LightIndex",2);
        using (var frame=Next()) { frame.SetLighting(entries,ambient,.5f); Draw(frame,material,target); frame.Present(); }
        Check(target,MathF.Cos(.2f),MathF.Cos(.6f),12f/32,1);
        foreach (var mode in new uint[] { 16,17 })
        {
            material.SetUInt("Mode",mode);
            using (var frame=Next()) { frame.SetLighting(entries,ambient,.5f); Draw(frame,material,target); frame.Present(); }
            if (mode==16) Check(target,3f/32,4f/32,5f/32,1); else Check(target,.1f,.2f,.3f,4f/16);
        }
        entries[2].DirectionType=new(1,0,0,2); entries[2].ColorIntensity=new(.5f,.2f,.3f,2);
        material.SetUInt("Mode",1);
        using (var frame=Next()) { frame.SetLighting(entries,ambient,.5f); Draw(frame,material,target); frame.Present(); }
        Check(target,1,.5f,.5f,1);
        material.SetUInt("Mode",3);
        using (var frame=Next())
        {
            frame.SetLighting(entries,ambient,.5f); frame.SetView(new() { View=new FMatrix4x4(1,0,0,-4, 0,1,0,-2, 0,0,1,-1, 0,0,0,1) });
            Draw(frame,material,target); frame.Present();
        }
        Check(target,.25f,.125f,.0625f,1);
        using (var frame=Next())
        {
            frame.SetLighting(entries,ambient,.5f);
            frame.SetView(new() { View=new FMatrix4x4(1,0,0,-4, 0,1,0,-2, 0,0,1,-1, 0,0,0,1) }); Draw(frame,material,target);
            frame.SetView(new() { View=new FMatrix4x4(1,0,0,-1, 0,1,0,-3, 0,0,1,-2, 0,0,0,1) }); Draw(frame,material,second); frame.Present();
        }
        Check(target,.25f,.125f,.0625f,1); Check(second,.0625f,.1875f,.125f,1);
        // Distinct captures/cameras within one submission cannot overwrite each other's light data.
        material.SetUInt("Mode",0); material.SetUInt("LightIndex",0);
        using (var frame=Next())
        {
            frame.SetLighting([Point(2,1)],ambient,.5f); Draw(frame,material,target);
            frame.SetLighting([Point(7,4)],ambient,.25f); Draw(frame,material,second); frame.Present();
        }
        Check(target,1f/64,2f/32,1f/16,1); Check(second,1f/64,7f/32,4f/16,1);
        // The real ECS scene path supplies lights and model/camera positions in the same world coordinates.
        var scene = new Scene(); var camera = new Entity(); camera.AddComponent(new FTransform3D { Position=new(4,0,0) }); camera.AddComponent(new SceneCamera()); scene.Entities.Add(camera);
        var objectLight = new PointLight();
        var obj = new Entity(); obj.AddComponent(new FTransform3D { Position=new(5,0,0) }); obj.AddComponent(new MeshRenderer { Mesh=mesh,Material=material }); obj.AddComponent(objectLight); scene.Entities.Add(obj);
        material.SetUInt("Mode",4);
        using (var renderer=new SceneRenderer())
        {
            using (var frame=Next()) { renderer.Draw(scene,frame,target); frame.Present(); }
            Check(target,0,1,0,1);
            objectLight.Enabled=false; material.SetUInt("Mode",0);
            using (var frame=Next()) { renderer.Draw(scene,frame,target); frame.Present(); }
            Check(target,0,0,0,1);
        }
        // Explicit camera-relative inputs use a zero camera and the same rebased model/light origin.
        material.SetUInt("Mode",15);
        using (var frame=Next())
        {
            var rebased=Point(1,1); rebased.PositionRange=new(1,0,0,10);
            frame.SetLighting([rebased],ambient,.5f); frame.SetView(new()); frame.BeginPass(target);
            frame.Draw(mesh,material,new FMatrix4x4(1,0,0,1, 0,1,0,0, 0,0,1,0, 0,0,0,1)); frame.EndPass(); frame.Present();
        }
        Check(target,0,1,0,1);
        using (var compute=context.CreateComputeProgram(compiler.CompileCompute(RuneShaderDefinition.Parse(ComputeSource),"Compute")))
        using (var storage=context.CreateRenderTarget(new(8,8) { Storage=true,DepthFormat=ForgeRenderTargetDepthFormat.None }))
        using (var frame=Next())
        {
            frame.SetLighting(entries,ambient,.5f); frame.SetView(new() { View=new FMatrix4x4(1,0,0,-4, 0,1,0,0, 0,0,1,0, 0,0,0,1) });
            frame.Dispatch(compute,storage,1); frame.Present(); Check(storage,3f/64,.5f,.25f,.5f);
        }

        string[] names=["Albedo","Normal","Roughness","Metallic","Occlusion","Emission"];
        byte[][] defaults=[[255,255,255,255],[128,128,255,255],[255,255,255,255],[0,0,0,255],[255,255,255,255],[0,0,0,255]];
        for (var index=0;index<6;++index)
        {
            material.SetUInt("Mode",(uint)(5+index)); Render(material,target); CheckBytes(target,defaults[index]);
        }
        var textures = Enumerable.Range(0,6).Select(index => context.CreateTexture(1,1,[(byte)(20+index*25),(byte)(40+index*20),(byte)(60+index*15),255],false)).ToArray();
        try
        {
            for (var index=0;index<6;++index) material.SetTexture(names[index],textures[index]);
            for (var index=0;index<6;++index)
            { material.SetUInt("Mode",(uint)(5+index)); Render(material,target); CheckBytes(target,[(byte)(20+index*25),(byte)(40+index*20),(byte)(60+index*15),255]); }
            material.SetUInt("Mode",13); material.SetFloat("RoughnessFactor",.2f); material.SetFloat("MetallicFactor",.3f); material.SetFloat("NormalStrength",.4f);
            other.SetUInt("Mode",13); other.SetFloat("RoughnessFactor",.7f); other.SetFloat("MetallicFactor",.8f); other.SetFloat("NormalStrength",.9f);
            using (var frame=Next()) { Draw(frame,material,target); Draw(frame,other,second); material.SetFloat("RoughnessFactor",.1f); frame.Present(); }
            Check(target,.2f,.3f,.4f,1); Check(second,.7f,.8f,.9f,1);
            material.SetUInt("Mode",6); other.SetUInt("Mode",6);
            using (var frame=Next()) { Draw(frame,material,target); Draw(frame,other,second); frame.Present(); }
            CheckBytes(target,[45,60,75,255]); CheckBytes(second,[128,128,255,255]);
        }
        finally { foreach (var texture in textures) texture.Dispose(); }
        using (var srgb=context.CreateTexture(1,1,[128,64,192,255],true))
        using (var linear=context.CreateTexture(1,1,[128,64,192,255],false))
        {
            material.SetUInt("Mode",5); material.SetTexture("Albedo",srgb); Render(material,target); CheckBytes(target,[55,13,134,255]);
            material.SetTexture("Albedo",linear); Render(material,target); CheckBytes(target,[128,64,192,255]);
        }
        foreach (var format in new[] { ForgeRenderTargetColorFormat.Rgba16Float,ForgeRenderTargetColorFormat.Rgba32Float })
        {
            using var hdr=context.CreateRenderTarget(new(8,8) { ColorFormat=format,DepthFormat=ForgeRenderTargetDepthFormat.None });
            material.SetUInt("Mode",11); using (var frame=Next()) { Draw(frame,material,hdr); frame.Present(); }
            using var color=hdr.GetColorTexture(); material.SetTexture("Albedo",color); material.SetUInt("Mode",12);
            Render(material,target); Check(target,2.5f/8,.5f,1,1);
        }
        using (var fallback=context.GetDefaultTexture("normal"))
        {
            try { fallback.Update(1,1,[0,0,0,255],false); throw new InvalidOperationException("Shared default texture was mutable."); }
            catch (InvalidOperationException error) when (error.Message.Contains("read-only",StringComparison.Ordinal)) { }
        }
        var imagePath=Path.Combine(Path.GetTempPath(),"lighting-data-map-"+Guid.NewGuid().ToString("N")+".png");
        try
        {
            File.WriteAllBytes(imagePath,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a0uUAAAAASUVORK5CYII="));
            using var assets=new ForgeAssetCache();
            var color=assets.LoadTexture("Color",imagePath,context,true); var data=assets.LoadTexture("Data",imagePath,context,false);
            if (color.ColorFormat!=ForgeRenderTargetColorFormat.Rgba8Srgb || data.ColorFormat!=ForgeRenderTargetColorFormat.Rgba8 || !ReferenceEquals(assets.GetTexture("Data"),data))
                throw new InvalidOperationException("Asset loading did not preserve explicit color-space selection.");
            material.SetTexture("Albedo",data); material.SetUInt("Mode",5); Render(material,target); Check(target,1,1,1,1);
        }
        finally { File.Delete(imagePath); }
        material.SetUInt("Mode",14);
        using (var frame=Next()) { frame.SetLighting([],ambient,.5f); Draw(frame,material,target); frame.Present(); }
        Check(target,.1f,.2f,.3f,1);
        // Camera scene color and intermediate effect targets must preserve HDR, too.
        var sceneCamera=camera.GetComponent<SceneCamera>()!;
        using (var renderer=new SceneRenderer())
        foreach (var format in new[] { ForgeRenderTargetColorFormat.Rgba16Float,ForgeRenderTargetColorFormat.Rgba32Float })
        {
            var source=""""
                Shader "HdrCameraEffect"
                {
                    RenderTarget "Scene"
                    {
                        External On
                        ColorFormats FORMAT
                        DepthFormat Depth32FloatStencil8
                    }
                    RenderTarget "Previous"
                    {
                        External On
                        ColorFormats FORMAT
                        DepthFormat Depth32FloatStencil8
                    }
                    Pass "Inspect"
                    {
                        Target Window
                        Draw Fullscreen
                        InputColor "Previous"
                        DepthTest Off
                        DepthWrite Off
                        Fragment = """
                        float4 main(float2 uv : TEXCOORD0) : SV_Target { float4 c=RuneSampleColor(uv); BODY return c; }
                        """
                    }
                }
                """";
            source=source.Replace("FORMAT",format.ToString(),StringComparison.Ordinal);
            using var copy=context.CreateRenderPipeline(RuneShaderDefinition.Parse(source.Replace("BODY","",StringComparison.Ordinal)),compiler);
            using var normalize=context.CreateRenderPipeline(RuneShaderDefinition.Parse(source.Replace("BODY","c.rgb /= 8;",StringComparison.Ordinal)),compiler);
            sceneCamera.SceneColorFormat=format; sceneCamera.PostProcessing.Add(copy); sceneCamera.PostProcessing.Add(normalize);
            try
            {
                material.SetUInt("Mode",11);
                using var frame=Next(); renderer.Draw(scene,frame,target); frame.Present();
                Check(target,2.5f/8,.5f,1,1);
                using var color=renderer.GetSceneColorTexture();
                if (color.ColorFormat!=format) throw new InvalidOperationException("Camera scene format was not propagated.");
            }
            finally { sceneCamera.PostProcessing.Clear(); }
        }

        ForgeRenderTarget Target() => context.CreateRenderTarget(new(8,8) { DepthFormat=ForgeRenderTargetDepthFormat.None });
        ForgeFrame Next() { if (!window.Update()) throw new InvalidOperationException("Lighting window closed."); return window.BeginFrame() ?? throw new InvalidOperationException("No lighting frame."); }
        void Draw(ForgeFrame frame, ForgeMaterial owner, ForgeRenderTarget output) { frame.BeginPass(output); frame.Draw(mesh,owner); frame.EndPass(); }
        void Render(ForgeMaterial owner, ForgeRenderTarget output) { using var frame=Next(); Draw(frame,owner,output); frame.Present(); }
    }
    private static ForgeLightData Point(float x, float intensity) => new() { PositionRange=new(x,2,3,10), DirectionType=new(0,0,0,1), ColorIntensity=new(1,.5f,.25f,intensity) };
    private static void Check(ForgeRenderTarget target, float r, float g, float b, float a) => CheckBytes(target,[(byte)MathF.Round(r*255),(byte)MathF.Round(g*255),(byte)MathF.Round(b*255),(byte)MathF.Round(a*255)]);
    private static void CheckBytes(ForgeRenderTarget target, byte[] expected)
    {
        var pixels=target.ReadColorRgba8();
        for (var index=0;index<pixels.Length;++index)
            if (Math.Abs(pixels[index]-expected[index%4])>2) throw new InvalidOperationException($"Lighting/texture oracle mismatch at byte {index}: {pixels[index]}, expected {expected[index%4]}.");
    }
}
