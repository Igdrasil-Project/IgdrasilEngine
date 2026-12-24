using IgdrasilEngine.Engine.Bifrost.Forge.Interop;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

public sealed partial class ForgeContext
{
    /// <summary>Uploads tightly packed RGBA8 slices in z order, with x varying fastest.</summary>
    public ForgeTexture CreateTexture3D(uint width, uint height, uint depth, ReadOnlySpan<byte> rgba, bool srgb = false) =>
        CreateLayeredTexture(width, height, depth, ForgeTextureKind.Texture3D, rgba, srgb);

    /// <summary>Uploads six square RGBA8 faces in +X, -X, +Y, -Y, +Z, -Z order.</summary>
    public ForgeTexture CreateTextureCube(uint faceSize, ReadOnlySpan<byte> rgba, bool srgb = true) =>
        CreateLayeredTexture(faceSize, faceSize, 1, ForgeTextureKind.TextureCube, rgba, srgb);

    private unsafe ForgeTexture CreateLayeredTexture(uint width, uint height, uint depth, ForgeTextureKind kind, ReadOnlySpan<byte> rgba, bool srgb)
    {
        CheckUsable();
        fixed (byte* pixels = rgba)
        {
            ForgeNative.Check(ForgeNative.CreateLayeredTexture(Handle, width, height, depth, (uint)kind, srgb ? 1 : 0,
                pixels, (ulong)rgba.Length, out var result));
            return new ForgeTexture(result, this, kind: kind);
        }
    }

    private readonly Dictionary<string,ForgeTexture> _defaultTextures = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Returns a caller-owned read-only handle to the context-wide linear white, black or neutral normal texture.</summary>
    /// <param name="name">Reserved default name: white, black, normal.</param>
    /// <returns>A retained texture. Dispose the returned handle after assignment; material bindings retain it.</returns>
    public ForgeTexture GetDefaultTexture(string name)
    {
        CheckUsable(); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_defaultTextures.TryGetValue(name,out var texture))
        {
            byte[] pixel = name.ToLowerInvariant() switch
            {
                "white" => [255,255,255,255], "black" => [0,0,0,255], "normal" => [128,128,255,255],
                _ => throw new ArgumentException("Unknown default texture; expected white, black or normal.",nameof(name))
            };
            texture = CreateTexture(1,1,pixel,false); _defaultTextures.Add(name,texture);
        }
        ForgeNative.Check(ForgeNative.RetainTexture(texture.Handle,out var retained));
        return new ForgeTexture(retained,this,true);
    }
    /// <inheritdoc />
    public override void Dispose()
    {
        if (IsDisposed) return; CheckThread();
        foreach (var texture in _defaultTextures.Values) texture.Dispose();
        _defaultTextures.Clear(); base.Dispose();
    }
}
