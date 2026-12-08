using System.Runtime.InteropServices;
using System.Text;
using IgdrasilEngine.Engine.Bifrost.Primitives.Image;
using IgdrasilEngine.Engine.Bifrost.Tools;
using IgdrasilEngine.Engine.Mathematics.Boxes;
using IgdrasilEngine.Engine.Mathematics.Vectors;
using IgdrasilLogging.Engine.Logging;
using SharpFont;

namespace IgdrasilEngine.Engine.Bifrost.Primitives;

/// <summary>FreeType font metrics and premultiplied glyph coverage atlas pages.</summary>
public class Font
{
    private const int PageGlyphCount = 128;

    static Font() => FreeTypeNativeLibrary.InstallResolver();
    private readonly Dictionary<Rune, FontGlyph> _glyphs = new();

    /// <summary>Registered font name.</summary>
    public string Name { get; }

    /// <summary>Reference size in pixels at which the atlas was rasterized.</summary>
    public float PixelSize { get; }

    /// <summary>Distance from the line top to the baseline in reference pixels.</summary>
    public float Ascender { get; }

    /// <summary>Distance between baselines in reference pixels.</summary>
    public float LineHeight { get; }

    /// <summary>RGBA atlas pages with glyph coverage in all four channels.</summary>
    public IReadOnlyList<RawImage> AtlasPages { get; }

    /// <summary>Rasterizes the Unicode character map of a TTF or OTF file.</summary>
    public Font(ILogger? logger, string name, string path, float size = 26.6f, LoadTarget target = LoadTarget.Normal,
        int atlasMargin = 1) : this(logger, name, library => new Face(library, path), size, target, atlasMargin, null)
    {
    }

    /// <summary>Rasterizes an in-memory TTF or OTF without writing it to disk.</summary>
    public Font(ILogger? logger, string name, byte[] data, float size = 26.6f, LoadTarget target = LoadTarget.Normal,
        int atlasMargin = 1) : this(logger, name, library => new Face(library, data, 0), size, target, atlasMargin, null)
    {
    }

    /// <summary>Rasterizes an in-memory font limited to the requested Unicode characters, plus space and fallback glyphs.</summary>
    public Font(ILogger? logger, string name, byte[] data, IEnumerable<Rune> characters, float size = 36)
        : this(logger, name, library => new Face(library, data, 0), size, LoadTarget.Normal, 1, characters)
    {
    }

    private Font(ILogger? logger, string name, Func<Library, Face> open, float size, LoadTarget target, int margin,
        IEnumerable<Rune>? characters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!float.IsFinite(size) || size <= 0 || size > 256) throw new ArgumentOutOfRangeException(nameof(size));
        if (margin < 0 || margin > 16) throw new ArgumentOutOfRangeException(nameof(margin));
        Name = name;
        PixelSize = MathF.Max(1, MathF.Round(size));
        using var library = new Library();
        using var face = open(library);
        face.SetPixelSizes(0, (uint)PixelSize);
        face.SelectCharmap(SharpFont.Encoding.Unicode);
        Ascender = face.Size.Metrics.Ascender.ToSingle();
        LineHeight = MathF.Max(1, face.Size.Metrics.Height.ToSingle());

        var pages = new List<RawImage>();
        var images = new List<RawImage>(PageGlyphCount);
        var pending = new List<Rune>(PageGlyphCount);
        foreach (var (rune, index) in EnumerateCharacters(face, characters))
        {
            face.LoadGlyph(index, LoadFlags.Render | LoadFlags.NoBitmap, target);
            var slot = face.Glyph;
            var bitmap = slot.Bitmap;
            var glyph = new FontGlyph(-1, default, new FVector2(bitmap.Width, bitmap.Rows),
                new FVector2(slot.BitmapLeft, slot.BitmapTop), slot.Advance.X.ToSingle());
            _glyphs.Add(rune, glyph);
            if (bitmap.Width == 0 || bitmap.Rows == 0) continue;

            images.Add(new RawImage((uint)bitmap.Width, (uint)bitmap.Rows, ReadCoverage(bitmap)));
            pending.Add(rune);
            if (images.Count == PageGlyphCount) PackPage();
        }

        if (images.Count != 0) PackPage();
        AtlasPages = pages.AsReadOnly();

        void PackPage()
        {
            var page = AtlasGenerator.GenerateAtlas(logger, images, out var remappers, margin, Name);
            for (var i = 0; i < pending.Count; i++)
            {
                var rune = pending[i];
                _glyphs[rune] = _glyphs[rune] with { Page = pages.Count, UV = remappers[i].UV };
            }
            pages.Add(page);
            images.Clear();
            pending.Clear();
        }
    }

    private static IEnumerable<(Rune Rune, uint Index)> EnumerateCharacters(Face face, IEnumerable<Rune>? characters)
    {
        if (characters is not null)
        {
            foreach (var rune in characters.Concat(" ?\uFFFD".EnumerateRunes()).Distinct())
            {
                var index = face.GetCharIndex((uint)rune.Value);
                if (index != 0) yield return (rune, index);
            }
            yield break;
        }

        var codePoint = face.GetFirstChar(out var glyph);
        while (glyph != 0)
        {
            if (codePoint <= 0x10FFFF && Rune.TryCreate((int)codePoint, out var rune))
                yield return (rune, glyph);
            codePoint = face.GetNextChar(codePoint, out glyph);
        }
    }

    private static byte[] ReadCoverage(FTBitmap bitmap)
    {
        var pitch = Math.Abs(bitmap.Pitch);
        var row = new byte[pitch];
        var coverage = new byte[bitmap.Width * bitmap.Rows];
        for (var y = 0; y < bitmap.Rows; y++)
        {
            Marshal.Copy(IntPtr.Add(bitmap.Buffer, y * bitmap.Pitch), row, 0, pitch);
            if (bitmap.PixelMode == PixelMode.Gray)
            {
                row.AsSpan(0, bitmap.Width).CopyTo(coverage.AsSpan(y * bitmap.Width));
                continue;
            }

            // LCD render targets contain subpixel samples and use a different geometry contract.
            if (bitmap.PixelMode != PixelMode.Mono)
                throw new NotSupportedException($"Unsupported coverage format: {bitmap.PixelMode}.");
            for (var x = 0; x < bitmap.Width; x++)
                coverage[y * bitmap.Width + x] = (row[x / 8] & (128 >> (x % 8))) == 0 ? (byte)0 : (byte)255;
        }
        return coverage;
    }

    /// <summary>Looks up a Unicode glyph and its atlas page.</summary>
    public bool TryGetGlyph(Rune rune, out FontGlyph glyph) => _glyphs.TryGetValue(rune, out glyph);

    /// <summary>Returns the character's UV rectangle within its atlas page.</summary>
    public FBox2 GetCharacterUV(char c) => Rune.TryCreate(c, out var rune) && TryGetGlyph(rune, out var glyph) ? glyph.UV : default;

    /// <summary>Returns the bitmap size in reference pixels.</summary>
    public FVector2 GetCharacterSize(char c) => Rune.TryCreate(c, out var rune) && TryGetGlyph(rune, out var glyph) ? glyph.Size : default;

    /// <summary>Measures unshaped text at the requested pixel size.</summary>
    public FVector2? GetStringSize(string text, float size)
    {
        var width = 0f;
        var lineWidth = 0f;
        var lines = 1;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\n')
            {
                width = MathF.Max(width, lineWidth);
                lineWidth = 0;
                lines++;
            }
            else if (TryGetGlyph(rune, out var glyph))
            {
                lineWidth += glyph.Advance;
            }
        }
        var scale = size / PixelSize;
        return new FVector2(MathF.Max(width, lineWidth) * scale, lines * LineHeight * scale);
    }
}
