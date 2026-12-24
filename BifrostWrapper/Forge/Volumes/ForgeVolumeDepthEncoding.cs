namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Encoding of the opaque Scene Depth input.</summary>
public enum ForgeVolumeDepthEncoding : uint
{
    /// <summary>Forge perspective projection in Vulkan clip space.</summary>
    Perspective,
    /// <summary>Positive view-space depth encoded as z / (1 + z).</summary>
    Reciprocal
}
