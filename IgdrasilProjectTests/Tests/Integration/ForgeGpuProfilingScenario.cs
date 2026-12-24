using System.Collections.Concurrent;
using System.Diagnostics;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Integration;

internal static class ForgeGpuProfilingScenario
{
    private const string Geometry = """"
        Shader "ProfileGeometry"
        {
            Pass "Geometry"
            {
                Target Window
                Draw Scene
                DepthTest Off
                DepthWrite Off
                Vertex = """
                float4 main(float3 p : POSITION) : SV_Position { return float4(p,1); }
                """
                Fragment = """
                float4 main() : SV_Target { return float4(0,1,0,1); }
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
        if (!errors.IsEmpty) throw new InvalidOperationException("GPU profiling validation errors:\n" + string.Join("\n",errors.Distinct().Take(8)));
    }

    private static void RunCore(string compilerPath)
    {
        var device = Environment.GetEnvironmentVariable("IGDRASIL_TEST_VULKAN_DEVICE");
        using var context = string.IsNullOrWhiteSpace(device) ? ForgeContext.CreateVulkan(true) : ForgeContext.CreateVulkan(device,true);
        using var window = context.OpenWindow(new() { Width = 64, Height = 48, Title = "Deferred GPU timestamps" });
        Require(!window.GpuProfilingEnabled && !window.TryGetGpuProfile(out _),"Profiling must default to off.");
        Require(window.GpuTimestampSupport.IsSupported,"The test device must support graphics timestamps.");
        var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(compilerPath);
        using var pipeline = context.CreateRenderPipeline(RuneShaderDefinition.Parse(ForgeComputePassScenario.Source),compiler);
        using var mesh = context.CreateMesh([
            new ForgeVertex(new(-1,-1,0),new(0,0),new(0,0,1)), new ForgeVertex(new(3,-1,0),new(2,0),new(0,0,1)),
            new ForgeVertex(new(-1,3,0),new(0,2),new(0,0,1))],[0u,1u,2u]);
        using var target = context.CreateRenderTarget(new(32,24) { DepthFormat = ForgeRenderTargetDepthFormat.None });
        using var first = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Geometry),compiler);
        using var second = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Geometry),compiler);
        using var manual = context.CreateMaterial(compiler.Compile(RuneShaderDefinition.Parse(Geometry),"Geometry"));
        using var white = context.CreateTexture(1,1,[255,255,255,255],false);
        manual.SetTexture(white);
        var schedule = new ForgeRenderSchedule();
        schedule.Submit(new("Первый",first,[pass => pass.Frame.Draw(mesh,pass.Material)]) { WindowTarget = target });
        schedule.Submit(new("Second",second,[pass => pass.Frame.Draw(mesh,pass.Material)]) { WindowTarget = target });
        using (var frame = Next()) { schedule.Execute(frame,32,24); frame.Present(); }
        var expected = target.ReadColorRgba8();
        Require(!window.TryGetGpuProfile(out _),"Disabled frame produced a profile.");
        window.GpuProfilingEnabled = true;
        using (var frame = Next())
        {
            Require(frame.IsGpuProfilingEnabled,"Frame lost the profiling option.");
            try { window.GpuProfilingEnabled = false; throw new InvalidOperationException("Active frame accepted profiling toggle."); }
            catch (ForgeException) { }
            Require(!window.TryGetGpuProfile(out _),"Unsubmitted frame produced a profile.");
            schedule.Execute(frame,32,24); frame.Present();
        }
        var batch = AwaitProfile();
        Check(batch,["Second/Geometry","Первый/Geometry","Present"]);
        Require(batch.Passes[0].Width == 32 && batch.Passes[0].Height == 24,"Logical pass dimensions were lost.");
        Require(expected.SequenceEqual(target.ReadColorRgba8()),"Profiling changed batched rendering output.");
        Require(!window.TryGetGpuProfile(out _),"A consumed profile was delivered twice.");
        using (var cancelled = Next()) pipeline.Execute(cancelled,17,19);
        Require(!window.TryGetGpuProfile(out _),"A cancelled frame produced a profile.");
        using (var failed = Next())
        {
            try { first.Execute(failed,32,24,_ => throw new ApplicationException("Expected callback failure.")); }
            catch (ApplicationException) { }
            Require(failed.IsDisposed,"Failed pass callback did not cancel its frame.");
        }
        Require(!window.TryGetGpuProfile(out _),"A failed callback produced a profile.");
        ulong serial = batch.FrameSerial;
        // Change target sizes, reuse every slot, and exceed the initial query pool capacity.
        foreach (var size in new uint[] { 17,33,17,33,17 })
        {
            using (var frame = Next()) { pipeline.Execute(frame,size,size+2); frame.Present(); }
            var profile = AwaitProfile();
            Check(profile,["Generate","Rasterize","Copy","CopyBack","Display"]);
            Require(profile.FrameSerial > serial,"GPU snapshot serial moved backwards."); serial = profile.FrameSerial;
            Require(profile.Passes.Take(4).All(pass => pass.Width == size && pass.Height == size+2),"Compute/graphics target dimensions are stale.");
            Require(profile.Passes[0].Kind == ForgeGpuPassKind.Compute && profile.Passes[1].Kind == ForgeGpuPassKind.Graphics,"Pass kinds are incorrect.");
        }
        using (var frame = Next())
        {
            for (var index = 0; index < 12; ++index)
            { frame.BeginPass(target); frame.LabelGpuPass("Manual " + index); frame.Draw(mesh,manual); frame.EndPass(); }
            frame.Present();
        }
        var grown = AwaitProfile();
        Check(grown,Enumerable.Range(0,12).Select(index => "Manual " + index).Append("Present").ToArray());
        Require(grown.FrameSerial > serial,"Pool growth lost frame identity.");
        // Do not poll between frames: ready snapshots are bounded and explicitly counted as dropped.
        for (var index = 0; index < 8; ++index)
        { using var frame = Next(); frame.Present(); }
        window.GpuProfilingEnabled = false;
        var pending = AwaitProfile();
        Require(pending.FrameSerial > grown.FrameSerial && pending.DroppedProfiles > grown.DroppedProfiles,"Coalescing lost its serial or dropped count.");
        // Drain any last in-flight capture before recording disabled frames.
        for (var index = 0; index < 4; ++index) { using var frame = Next(); frame.Present(); }
        while (window.TryGetGpuProfile(out _)) { }
        using (var frame = Next()) frame.Present();
        Require(!window.TryGetGpuProfile(out _),"Disabled profiling reused stale queries.");

        ForgeFrame Next()
        {
            Require(window.Update(),"Profiling window closed.");
            return window.BeginFrame() ?? throw new InvalidOperationException("No profiling frame.");
        }
        ForgeGpuFrameProfile AwaitProfile()
        {
            var timeout = Stopwatch.StartNew();
            while (timeout.Elapsed < TimeSpan.FromSeconds(10))
            {
                if (window.TryGetGpuProfile(out var profile)) return profile;
                Thread.Sleep(2);
            }
            throw new InvalidOperationException("GPU profile did not become ready after submission (without starting another frame).");
        }
    }

    private static void Check(ForgeGpuFrameProfile profile, string[] names)
    {
        Require(double.IsFinite(profile.DurationMilliseconds) && profile.DurationMilliseconds > 0,"Invalid frame timestamp duration.");
        Require(profile.Passes.Select(pass => pass.Name).SequenceEqual(names),"GPU pass order/names: " + string.Join(",",profile.Passes.Select(pass => pass.Name)));
        Require(profile.Passes.All(pass => double.IsFinite(pass.DurationMilliseconds) && pass.DurationMilliseconds >= 0 && pass.Width > 0 && pass.Height > 0),"Invalid pass timestamps/dimensions.");
        Require(profile.Passes.Any(pass => pass.DurationMilliseconds > 0),"All GPU pass durations are zero.");
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
