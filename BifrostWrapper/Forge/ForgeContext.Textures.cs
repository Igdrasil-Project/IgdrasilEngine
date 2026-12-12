using IgdrasilEngine.Engine.Bifrost.Forge.Interop;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

public sealed partial class ForgeContext
{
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
