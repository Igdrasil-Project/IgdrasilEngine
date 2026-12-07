using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Image;

namespace IgdrasilEngine.Engine.Render.UI.Forge;

/// <summary>Maps UI source IDs to owned premultiplied-alpha textures.</summary>
/// <remarks>Register assets and dispose the resolver on the Forge owner thread.</remarks>
public sealed class ForgeUiImageResolver(ForgeContext context) : IForgeUiImageResolver, IDisposable
{
    private readonly Dictionary<string, ForgeTexture> _textures = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>Decodes a stream and registers it under a source ID. The caller owns the stream.</summary>
    public void Register(string source, Stream stream) => Register(source, new RawImage(stream));

    /// <summary>Uploads straight-alpha RGBA data under a source ID, replacing an earlier texture for that ID.</summary>
    public void Register(string source, RawImage image)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (image.Width == 0 || image.Height == 0 || image.Data is null ||
            (ulong)image.Width * image.Height != (ulong)image.Data.Length / 4 || image.Data.Length % 4 != 0)
            throw new ArgumentException("Expected a non-empty RGBA image.", nameof(image));

        var pixels = (byte[])image.Data.Clone();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3];
            for (var channel = 0; channel < 3; channel++)
                pixels[i + channel] = (byte)((pixels[i + channel] * alpha + 127) / 255);
        }

        var texture = context.CreateTexture(image.Width, image.Height, pixels, srgb: false);
        if (_textures.Remove(source, out var previous)) previous.Dispose();
        _textures.Add(source, texture);
    }

    /// <inheritdoc />
    public ForgeTexture? Resolve(string source) => _textures.GetValueOrDefault(source);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var texture in _textures.Values) texture.Dispose();
        _textures.Clear();
    }
}
