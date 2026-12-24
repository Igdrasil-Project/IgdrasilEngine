using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Describes one numeric material or instance property in the packed 16-byte Forge GPU layout.</summary>
internal readonly record struct ForgeNumericProperty(string Name, ShaderPropertyType Type, int Slot)
{
    /// <summary>Number of float components in a vector or scalar property.</summary>
    internal int ComponentCount => Type switch
    {
        ShaderPropertyType.Vector2 => 2,
        ShaderPropertyType.Vector3 => 3,
        ShaderPropertyType.Vector4 => 4,
        _ => 1
    };

    /// <summary>Square dimension of a matrix property, or zero for non-matrix properties.</summary>
    internal int MatrixSize => Type switch
    {
        ShaderPropertyType.Matrix2x2 => 2,
        ShaderPropertyType.Matrix3x3 => 3,
        ShaderPropertyType.Matrix4x4 => 4,
        _ => 0
    };

    /// <summary>True for scalar property types.</summary>
    internal bool IsScalar => Type is ShaderPropertyType.Float or ShaderPropertyType.Int or ShaderPropertyType.UInt or ShaderPropertyType.Bool;

    /// <summary>True for vector property types.</summary>
    internal bool IsVector => Type is ShaderPropertyType.Vector2 or ShaderPropertyType.Vector3 or ShaderPropertyType.Vector4;

    /// <summary>True for matrix property types.</summary>
    internal bool IsMatrix => MatrixSize != 0;

    /// <summary>Slot swizzle selecting the active components of a vector property.</summary>
    internal string VectorSwizzle => Type switch
    {
        ShaderPropertyType.Vector2 => "xy",
        ShaderPropertyType.Vector3 => "xyz",
        _ => string.Empty
    };

    /// <summary>Component swizzle selecting one matrix row from the packed float4 slot.</summary>
    internal string MatrixRowSwizzle => Type switch
    {
        ShaderPropertyType.Matrix2x2 => "xy",
        ShaderPropertyType.Matrix3x3 => "xyz",
        _ => string.Empty
    };
}
