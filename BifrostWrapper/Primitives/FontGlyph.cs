using IgdrasilEngine.Engine.Mathematics.Boxes;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Primitives;

/// <summary>A rasterized glyph measured in the font atlas's reference pixels.</summary>
/// <param name="Page">Atlas page, or -1 for spacing glyphs with no bitmap.</param>
/// <param name="UV">Rectangle within the atlas page.</param>
/// <param name="Size">Bitmap size in pixels.</param>
/// <param name="Bearing">Offset from the pen to the glyph's left and top edges, positive upwards on Y.</param>
/// <param name="Advance">Horizontal pen advance in pixels.</param>
public readonly record struct FontGlyph(int Page, FBox2 UV, FVector2 Size, FVector2 Bearing, float Advance);
