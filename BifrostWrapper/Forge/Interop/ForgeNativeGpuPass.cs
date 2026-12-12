using System.Runtime.InteropServices;

namespace IgdrasilEngine.Engine.Bifrost.Forge.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct ForgeNativeGpuPass
{
    public double Milliseconds;
    public uint PassIndex, Kind, Width, Height, LabelOffset, LabelLength;
}
