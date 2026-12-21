using IgdrasilEngine.Engine.Mathematics.Vectors;
namespace IgdrasilEngine.Engine.Bifrost.Forge;
public readonly record struct ForgeVolumeRayMapping(FVector3 Origin, uint Resolution, uint X, uint Y, uint Stride)
{
    internal static void Bind(ForgeParameters parameters, ForgeVolumeRayMapping? mapping)
    {
        parameters.SetUInt("VolumeRayProjection", mapping.HasValue ? 1u : 0u);
        if (mapping is not { } m) return;
        parameters.SetVector("VolumeRayOrigin", m.Origin);
        parameters.SetVector("VolumeRayMapping", new FVector4(2 * m.Resolution, m.Resolution, m.X, m.Y));
        parameters.SetUInt("VolumeRayStride", m.Stride);
    }
}
