using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Conservative bounds and the application-defined medium instance occupying them.</summary>
/// <param name="VolumeId">Unique, nonzero ID for this frame.</param>
/// <param name="LocalToWorld">Finite invertible affine transform from local to rendering world space.</param>
/// <param name="HalfExtents">Positive half-extents or ellipsoid semi-axes in local units.</param>
/// <param name="Shape">Analytical bound used for ray intervals. The medium determines where matter is present.</param>
/// <param name="MediumType">Application-defined medium implementation ID for shader dispatch.</param>
/// <param name="MediumParametersIndex">Application-defined instance row. Multiple volumes may reference the same row.</param>
public sealed record ForgeVolumeDescriptor(uint VolumeId, FMatrix4x4 LocalToWorld, FVector3 HalfExtents,
    ForgeVolumeShape Shape = ForgeVolumeShape.Box, uint MediumType = 0, uint MediumParametersIndex = 0)
{
    internal BoundingSphere? Sphere { get; init; }
}
