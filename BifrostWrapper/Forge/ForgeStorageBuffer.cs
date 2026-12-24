using IgdrasilEngine.Engine.Bifrost.Forge.Interop;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>An immutable read-only storage buffer retained by submitted Forge frames.</summary>
public sealed class ForgeStorageBuffer : ForgeObject
{
    internal ForgeStorageBuffer(ulong handle, ForgeContext context) : base(handle, context) { }

    internal ForgeStorageBuffer Retain()
    {
        CheckUsable();
        ForgeNative.Check(ForgeNative.RetainStorageBuffer(Handle, out var result));
        return new ForgeStorageBuffer(result, Context!);
    }
}
