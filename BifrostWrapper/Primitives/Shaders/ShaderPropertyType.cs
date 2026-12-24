namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

public enum ShaderPropertyType
{
    Float,
    Double,
    Int,
    UInt,
    Bool,
    Vector2,
    Vector3,
    Vector4,
    Texture2D,
    String,
    /// <summary>Float 2x2 matrix.</summary>
    Matrix2x2,
    /// <summary>Float 3x3 matrix.</summary>
    Matrix3x3,
    /// <summary>Float 4x4 matrix.</summary>
    Matrix4x4,
    /// <summary>Unsigned integer sampled texture accessed by exact texel loads.</summary>
    UIntTexture2D,
    /// <summary>Sampled normalized 3D texture.</summary>
    Texture3D,
    /// <summary>Sampled normalized cubemap.</summary>
    TextureCube,
    /// <summary>Read-only StructuredBuffer of 32-bit words bound at runtime.</summary>
    StorageBuffer
}
