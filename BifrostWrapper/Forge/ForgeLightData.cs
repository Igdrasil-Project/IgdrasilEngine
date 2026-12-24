using System.Runtime.InteropServices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>RuneLightData ABI: four 16-byte vectors, stride 64. Positions use rendering world space.</summary>
[StructLayout(LayoutKind.Explicit, Size = 64)]
public struct ForgeLightData
{
    /// <summary>Rendering-world position xyz and positive range w; zero for directional lights.</summary>
    [FieldOffset(0)] public FVector4 PositionRange;
    /// <summary>Normalized light-travel direction xyz and exact type w: directional 0, point 1, spot 2.</summary>
    [FieldOffset(16)] public FVector4 DirectionType;
    /// <summary>Linear RGB and nonnegative intensity.</summary>
    [FieldOffset(32)] public FVector4 ColorIntensity;
    /// <summary>Cosines of inner/outer half-cone angles xy; reserved zw are zero.</summary>
    [FieldOffset(48)] public FVector4 Parameters;
}
