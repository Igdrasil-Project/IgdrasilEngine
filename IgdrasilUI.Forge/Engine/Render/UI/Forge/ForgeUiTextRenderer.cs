using System.Text;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives;
using IgdrasilEngine.Engine.Render.UI.Documents.Elements;
using IgdrasilEngine.Engine.Render.UI.Layout;
using IgdrasilEngine.Engine.Render.UI.Rendering;

namespace IgdrasilEngine.Engine.Render.UI.Forge;

/// <summary>Renders text from registered Bifrost font atlases.</summary>
/// <remarks>Register and dispose on the Forge owner thread. Layout uses individual Unicode glyphs and simple line breaking.</remarks>
public sealed class ForgeUiTextRenderer(ForgeContext context) : IForgeUiTextRenderer, IDisposable
{
    private readonly Dictionary<string, (Font Font, ForgeTexture?[] Pages)> _fonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ForgeUiFallbackAtlas _fallback = new(context);
    private bool _disposed;

    /// <summary>Family used when a text command has no matching registered family.</summary>
    public string? DefaultFamily { get; set; }

    /// <summary>Registers a Bifrost font under its name. Replacing a family releases its previous GPU atlas.</summary>
    public void Register(Font font)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(font);
        var pages = new ForgeTexture?[font.AtlasPages.Count];
        if (_fonts.Remove(font.Name, out var previous)) Release(previous.Pages);
        _fonts.Add(font.Name, (font, pages));
        DefaultFamily ??= font.Name;
    }

    /// <summary>Reads a TTF or OTF stream and registers it under a CSS font-family name. The caller owns the stream.</summary>
    /// <param name="family">Name referenced by the document's font-family style.</param>
    /// <param name="stream">Font bytes.</param>
    /// <param name="atlasPixelSize">Reference rasterization size in pixels.</param>
    /// <param name="characters">Optional subset of Unicode glyphs to include.</param>
    public void Register(string family, Stream stream, float atlasPixelSize = 36, IEnumerable<Rune>? characters = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var data = buffer.ToArray();
        Register(characters is null
            ? new Font(null, family, data, atlasPixelSize)
            : new Font(null, family, data, characters, atlasPixelSize));
    }

    /// <inheritdoc />
    public void DrawText(ForgeFrame frame, UiDrawTextCommand command, uint width, uint height, ForgeUiRenderer renderer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrEmpty(command.Text) || !float.IsFinite(command.FontSize) || command.FontSize <= 0) return;

        if (Resolve(command.FontFamily) is not { } entry)
        {
            _fallback.Draw(frame, command, width, height, renderer);
            return;
        }

        var (font, pages) = entry;
        var scale = command.FontSize / font.PixelSize;
        var tint = ForgeUiRenderer.Premultiply(command.Color, command.Opacity);
        var columns = int.TryParse(command.Element.GetAttribute("columns"), out var count) ? Math.Max(1, count) : int.MaxValue;
        var left = command.Rect.X;
        var x = left;
        var baseline = command.Rect.Y + font.Ascender * scale;
        var column = 0;
        var previousCarriageReturn = false;
        var align = command.Alignment ?? (
            command.Element is TextElement textElement 
                ? textElement.Alignment 
                : TextAlignment.Left
        );
        var alignFactor = align switch
        {
            TextAlignment.Left => 0,
            TextAlignment.Center => 0.5f,
            TextAlignment.Right => 1,
            TextAlignment.Justify => 0,
            _ => throw new ArgumentOutOfRangeException()
        };

        var lineDraws = new List<(UiRect, ForgeTexture, ForgeUvTransform)>();
        var textLength = 0f;
        foreach (var rune in command.Text.EnumerateRunes())
        {
            if (rune.Value == '\n' && previousCarriageReturn)
            {
                previousCarriageReturn = false;
                continue;
            }
            previousCarriageReturn = rune.Value == '\r';
            var newline = rune.Value is '\r' or '\n';
            if (newline || column == columns)
            {
                x = left;
                baseline += font.LineHeight * scale;
                column = 0;
            }
            if (newline)
            {
                FlushLine();
                continue;
            }

            column++;
            if (!font.TryGetGlyph(rune, out var glyph) &&
                !font.TryGetGlyph(Rune.ReplacementChar, out glyph) &&
                !font.TryGetGlyph(new Rune('?'), out glyph)) continue;

            if (glyph.Page >= 0)
            {
                var atlas = font.AtlasPages[glyph.Page];
                var texture = pages[glyph.Page] ??= context.CreateTexture(atlas.Width, atlas.Height, atlas.Data, srgb: false);
                var rect = new UiRect(x + glyph.Bearing.X * scale, baseline - glyph.Bearing.Y * scale,
                    glyph.Size.X * scale, glyph.Size.Y * scale);
                var uv = glyph.UV;
                lineDraws.Add((rect, texture, new ForgeUvTransform(uv.Size.X, uv.Size.Y, uv.Min.X, uv.Min.Y)));
                // renderer.DrawQuad(frame, rect, texture, tint, width, height,
                //     new ForgeUvTransform(uv.Size.X, uv.Size.Y, uv.Min.X, uv.Min.Y));
            }
            textLength += glyph.Advance * scale;
            x += glyph.Advance * scale;
        }
        FlushLine();
        return;

        void FlushLine()
        {
            var shift = (command.Rect.Width - textLength) * alignFactor;
            foreach (var (uiRect, forgeTexture, forgeUvTransform) in lineDraws)
            {
                var rect = new UiRect(uiRect.X + shift, uiRect.Y, uiRect.Width, uiRect.Height);
                renderer.DrawQuad(frame, rect, forgeTexture, tint, width, height, forgeUvTransform);
            }
            lineDraws.Clear();
            textLength = 0f;
        }
    }

    private (Font Font, ForgeTexture?[] Pages)? Resolve(string? family)
    {
        if (!string.IsNullOrWhiteSpace(family))
            foreach (var name in family.Split(','))
                if (_fonts.TryGetValue(name.Trim().Trim('\'', '"'), out var font)) return font;

        return DefaultFamily is not null && _fonts.TryGetValue(DefaultFamily, out var fallback) ? fallback : null;
    }

    private static void Release(ForgeTexture?[] pages)
    {
        foreach (var page in pages) page?.Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var entry in _fonts.Values) Release(entry.Pages);
        _fonts.Clear();
        _fallback.Dispose();
    }
}
