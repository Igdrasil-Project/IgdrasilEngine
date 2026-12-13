using System.Runtime.InteropServices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct ForgeNativeColorAttachment
{
    internal uint Load, Store;
    internal FVector4 Clear;
    internal uint X,Y,Z,W;
    internal static ForgeNativeColorAttachment From(ForgeColorAttachmentOptions value) => new()
    { Load = (uint)value.Load, Store = (uint)value.Store, Clear = value.ClearColor, X = value.ClearUintX, Y = value.ClearUintY, Z = value.ClearUintZ, W = value.ClearUintW };
}
