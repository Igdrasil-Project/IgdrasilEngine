using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Render.UI.Layout;
using IgdrasilEngine.Engine.Render.UI.Rendering;

namespace IgdrasilEngine.Engine.Render.UI.Forge;

// Keeps font-free applications and diagnostic UI usable with one shared glyph texture.
internal sealed class ForgeUiFallbackAtlas(ForgeContext context) : IDisposable
{
    private const int CellWidth = 7;
    private const int CellHeight = 9;
    private const int AtlasColumns = 16;
    private readonly Dictionary<char, ForgeUvTransform> _glyphs = new();
    private ForgeTexture? _texture;

    internal void Draw(ForgeFrame frame, UiDrawTextCommand command, uint width, uint height, ForgeUiRenderer renderer)
    {
        var texture = _texture ??= CreateAtlas();
        var columns = int.TryParse(command.Element.GetAttribute("columns"), out var count) ? Math.Max(1, count) : 200;
        var preserveCase = command.Element.GetAttribute("preserve-case") == "true";
        var tint = ForgeUiRenderer.Premultiply(command.Color, command.Opacity);
        var scale = command.FontSize / 7f;
        var column = 0;
        var row = 0;
        foreach (var character in command.Text)
        {
            if (character == '\r') continue;
            if (character == '\n' || column >= columns)
            {
                column = 0;
                row++;
                if (character == '\n') continue;
            }

            var key = ForgeUiBitmapFont.ResolveGlyph(character, preserveCase);
            if (_glyphs.TryGetValue(key, out var uv))
            {
                var rect = new UiRect(command.Rect.X + column * 6 * scale, command.Rect.Y + row * 10 * scale,
                    5 * scale, 7 * scale);
                renderer.DrawQuad(frame, rect, texture, tint, width, height, uv);
            }
            column++;
        }
    }

    private ForgeTexture CreateAtlas()
    {
        var keys = ForgeUiBitmapFont.GlyphKeys.ToArray();
        var width = AtlasColumns * CellWidth;
        var height = ((keys.Length + AtlasColumns - 1) / AtlasColumns) * CellHeight;
        var coverage = new byte[width * height * 4];
        for (var index = 0; index < keys.Length; index++)
        {
            var glyph = ForgeUiBitmapFont.Rows(keys[index], preserveCase: true);
            var left = index % AtlasColumns * CellWidth + 1;
            var top = index / AtlasColumns * CellHeight + 1;
            _glyphs[keys[index]] = new ForgeUvTransform(5f / width, 7f / height, (float)left / width, (float)top / height);
            for (var y = 0; y < 7; y++)
            for (var x = 0; x < 5; x++)
                if ((glyph[y] & (1 << (4 - x))) != 0)
                    coverage.AsSpan(((top + y) * width + left + x) * 4, 4).Fill(255);
        }
        return context.CreateTexture((uint)width, (uint)height, coverage, srgb: false);
    }

    public void Dispose() => _texture?.Dispose();
}
