using IgdrasilEngine.Engine.Bifrost.Forge.Interop;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>A native texture, image view and sampler. Materials retain assigned texture data.</summary>
public sealed class ForgeTexture : ForgeObject
{
    internal bool IsReadOnlyDefault { get; }
    /// <summary>The sampled texture dimension.</summary>
    public ForgeTextureKind Kind { get; }
    /// <summary>Forge currently creates only single-mip sampled images, render-target views and external images.</summary>
    public uint MipLevels { get { CheckUsable(); return 1; } }
    internal ForgeTexture(ulong handle, ForgeContext context, bool readOnlyDefault = false, ForgeTextureKind kind = ForgeTextureKind.Texture2D) : base(handle, context)
    { IsReadOnlyDefault = readOnlyDefault; Kind = kind; }

    /// <summary>Retains the same image with an independent sampler; no pixels are copied. The returned view owns its sampler and preserves source lifetime and feedback checks.</summary>
    public ForgeTexture WithSampler(ForgeSamplerOptions options)
    {
        CheckUsable(); ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Filter) || !Enum.IsDefined(options.AddressU) || !Enum.IsDefined(options.AddressV)) throw new ArgumentOutOfRangeException(nameof(options));
        ForgeNative.Check(ForgeNative.TextureWithSampler(Handle,(uint)options.Filter,(uint)options.AddressU,(uint)options.AddressV,out var handle));
        return new ForgeTexture(handle, Context!, kind: Kind);
    }
    /// <summary>Color format of this sampled view; None denotes a depth view.</summary>
    public ForgeRenderTargetColorFormat ColorFormat
    { get { CheckUsable(); ForgeNative.Check(ForgeNative.TextureColorFormat(Handle,out var format)); return (ForgeRenderTargetColorFormat)format; } }

    /// <summary>Retains the native image independently of this managed handle, for an imported compute owner.</summary>
    /// <returns>An independently disposable handle for the same texture.</returns>
    public ForgeTexture Retain()
    {
        CheckUsable();
        ForgeNative.Check(ForgeNative.RetainTexture(Handle, out var retained));
        return new ForgeTexture(retained, Context!, IsReadOnlyDefault, Kind);
    }

    /// <summary>Exports three owned OS handles (Win32 NT handles or Linux FDs) exactly once, before external publication.</summary>
    /// <returns>Handles that must outlive imported compute objects.</returns>
    public ForgeExternalTextureHandles ExportExternalHandles()
    {
        CheckUsable();
        ForgeNative.Check(ForgeNative.ExportExternalTexture(Handle, out var memory, out var toCompute, out var toGraphics, out var width, out var height));
        return new ForgeExternalTextureHandles(memory, toCompute, toGraphics, width, height);
    }

    /// <summary>Enqueues graphics acquisition after an external writer has released memory and signaled completion.</summary>
    public void PublishExternalWrite()
    {
        CheckUsable();
        ForgeNative.Check(ForgeNative.PublishExternalTexture(Handle));
    }

    /// <summary>Replaces this texture's tightly packed RGBA8 pixels without changing its dimensions or color-space.</summary>
    public unsafe void Update(uint width, uint height, ReadOnlySpan<byte> rgba, bool srgb = true)
    {
        CheckUsable();
        if (Kind != ForgeTextureKind.Texture2D) throw new InvalidOperationException("Layered textures are immutable. Bind a replacement to update their contents.");
        if (IsReadOnlyDefault) throw new InvalidOperationException("Shared default textures are read-only; create a texture for mutable data.");
        fixed (byte* pixels = rgba)
            ForgeNative.Check(ForgeNative.UpdateTexture(Handle, width, height, srgb ? 1 : 0, pixels, (ulong)rgba.Length));
    }
}
