using System.Runtime.InteropServices;

namespace IgdrasilEngine.Engine.Bifrost.Forge.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct ForgeNativeGpuProfile
{
    public ulong FrameSerial;
    public double Milliseconds;
    public ulong DroppedProfiles;
    public uint PassCount, LabelBytes;
}
