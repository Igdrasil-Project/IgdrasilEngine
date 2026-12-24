namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Spatial filter for separately integrated volume radiance and transmittance.</summary>
public enum ForgeVolumeSpatialFilter : uint
{
    /// <summary>Use the nearest optical sample.</summary>
    Nearest,
    /// <summary>Interpolate the four neighboring optical samples.</summary>
    Bilinear,
    /// <summary>Reduce the weight of samples whose opaque depth differs from the scene.</summary>
    DepthAware
}
