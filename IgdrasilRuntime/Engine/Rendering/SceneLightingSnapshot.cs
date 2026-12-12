using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;
using IgdrasilEngine.Engine.Rendering.Components;

namespace IgdrasilEngine.Engine.Rendering;

/// <summary>Rendering-ready lights captured with camera/object transforms after the ECS update barrier.</summary>
public sealed class SceneLightingSnapshot
{
    /// <summary>Shared empty capture.</summary>
    public static SceneLightingSnapshot Empty { get; } = new(FVector3.One,0,[]);
    /// <summary>Linear ambient RGB, evaluated separately from local lights.</summary>
    public FVector3 AmbientColor { get; }
    /// <summary>Nonnegative ambient multiplier.</summary>
    public float AmbientIntensity { get; }
    /// <summary>Captured values in rendering world coordinates, independent of later ECS edits.</summary>
    public ReadOnlyMemory<ForgeLightData> ActiveLights { get; }
    internal SceneLightingSnapshot(FVector3 ambientColor, float ambientIntensity, ForgeLightData[] lights)
    { AmbientColor = ambientColor; AmbientIntensity = ambientIntensity; ActiveLights = lights; }

    internal static ForgeLightData Capture(SceneLight light, FMatrix4x4 world)
    {
        var spot = light as SpotLight;
        var local = light as PointLight;
        var position = local is null ? FVector3.Zero : new FVector3(world * new FVector4(0,0,0,1));
        var direction = local is not null && spot is null ? FVector3.Zero : new FVector3(world * new FVector4(0,0,-1,0)).Normalized;
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z) ||
            !float.IsFinite(direction.X) || !float.IsFinite(direction.Y) || !float.IsFinite(direction.Z) || (local is null || spot is not null) && direction.LengthSquared == 0)
            throw new InvalidOperationException("Light world transform must produce a finite position and a nonzero direction.");
        return new()
        {
            PositionRange = new(position.X,position.Y,position.Z,local?.Range ?? 0),
            DirectionType = new(direction.X,direction.Y,direction.Z,spot is not null ? 2 : local is not null ? 1 : 0),
            ColorIntensity = new(light.Color.X,light.Color.Y,light.Color.Z,light.Intensity),
            Parameters = spot is null ? new(0,0,0,0) : new(MathF.Cos(spot.InnerAngle),MathF.Cos(spot.OuterAngle),0,0)
        };
    }
}
