using System.Diagnostics.CodeAnalysis;
using IgdrasilEngine.Engine.Bifrost.Forge.Interop;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

public sealed partial class ForgeWindow
{
    private bool _gpuProfilingEnabled;
    /// <summary>Capabilities of this window's graphics queue; inspect before enabling profiling.</summary>
    public ForgeGpuTimestampSupport GpuTimestampSupport
    {
        get { CheckUsable(); ForgeNative.Check(ForgeNative.GpuProfilingSupport(Handle,out var period,out var bits)); return new(bits,period); }
    }
    /// <summary>Opt-in GPU profiling for subsequently acquired frames. Change only outside an active frame.</summary>
    public bool GpuProfilingEnabled
    {
        get { CheckUsable(); return _gpuProfilingEnabled; }
        set
        {
            CheckUsable(); ForgeNative.Check(ForgeNative.SetGpuProfiling(Handle,value ? 1 : 0)); _gpuProfilingEnabled = value;
        }
    }
    /// <summary>Consumes the latest completed captured frame, or returns false without waiting. Older undelivered results may be coalesced.</summary>
    /// <param name="profile">Completed immutable profile; null when no new completed capture is available.</param>
    /// <returns>True when a new profile was copied. This method never waits for GPU completion.</returns>
    public unsafe bool TryGetGpuProfile([NotNullWhen(true)] out ForgeGpuFrameProfile? profile)
    {
        CheckUsable(); profile = null;
        ForgeNative.Check(ForgeNative.PeekGpuProfile(Handle,out var header,out var ready));
        if (ready == 0) return false;
        if (header.PassCount > 65536 || header.LabelBytes > 64*1024*1024) throw new ForgeException("GPU profile exceeds protocol limits.");
        var passes = new ForgeNativeGpuPass[header.PassCount];
        var labels = new byte[header.LabelBytes];
        fixed (ForgeNativeGpuPass* passData = passes)
        fixed (byte* labelData = labels)
            ForgeNative.Check(ForgeNative.ReadGpuProfile(Handle,header.FrameSerial,passData,(uint)passes.Length,labelData,(uint)labels.Length));
        profile = ForgeGpuFrameProfile.FromNative(header,passes,labels); return true;
    }
}
