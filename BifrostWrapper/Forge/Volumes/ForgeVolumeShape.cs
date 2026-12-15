namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Local shape inside the rasterized bounding box.</summary>
public enum ForgeVolumeShape : uint
{
    /// <summary>A box with the descriptor's half-extents.</summary>
    Box,
    /// <summary>An ellipsoid with the descriptor's semi-axes.</summary>
    Ellipsoid
}
