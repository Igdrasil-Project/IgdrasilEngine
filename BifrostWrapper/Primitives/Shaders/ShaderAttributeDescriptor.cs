namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Shared declarative attribute contract for parser validation and language tooling.</summary>
public sealed record ShaderAttributeDescriptor(string Name, ShaderAttributeCategory Category, string Signature, string Documentation, string ArgumentKind, int MinimumArguments, int MaximumArguments, string PropertyKind)
{
    /// <summary>Whether this contract applies to a property type.</summary>
    public bool Supports(ShaderPropertyType type) => PropertyKind switch
    {
        "numeric" => type is ShaderPropertyType.Float or ShaderPropertyType.Double or ShaderPropertyType.Int or ShaderPropertyType.UInt or ShaderPropertyType.Vector2 or ShaderPropertyType.Vector3 or ShaderPropertyType.Vector4,
        "scalar" => type is ShaderPropertyType.Float or ShaderPropertyType.Double or ShaderPropertyType.Int or ShaderPropertyType.UInt,
        "integer" => type is ShaderPropertyType.Int or ShaderPropertyType.UInt,
        "color" => type is ShaderPropertyType.Vector3 or ShaderPropertyType.Vector4,
        "texture" => type is ShaderPropertyType.Texture2D or ShaderPropertyType.UIntTexture2D or ShaderPropertyType.Texture3D or ShaderPropertyType.TextureCube,
        "floatTexture" => type is ShaderPropertyType.Texture2D or ShaderPropertyType.Texture3D or ShaderPropertyType.TextureCube,
        _ => true
    };
}
