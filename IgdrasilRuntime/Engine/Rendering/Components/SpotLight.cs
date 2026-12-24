using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.Rendering.Components;

/// <summary>Light traveling down world -Z, with half-cone angles in radians: 0 &lt;= inner &lt;= outer &lt; pi/2.</summary>
[Serializable, LimitCount]
public sealed class SpotLight : PointLight
{
    [SerializableField] private float _innerAngle = MathF.PI / 8;
    [SerializableField] private float _outerAngle = MathF.PI / 4;
    /// <summary>Inner half-cone angle in radians. Use SetAngles to change both limits atomically.</summary>
    public float InnerAngle { get => _innerAngle; set => SetAngles(value,_outerAngle); }
    /// <summary>Outer half-cone angle in radians.</summary>
    public float OuterAngle { get => _outerAngle; set => SetAngles(_innerAngle,value); }
    /// <summary>Sets finite half-cone angles without an invalid intermediate state.</summary>
    /// <param name="inner">Inner half-angle, nonnegative.</param>
    /// <param name="outer">Outer half-angle, positive and less than pi/2.</param>
    public void SetAngles(float inner, float outer)
    {
        if (!float.IsFinite(inner) || !float.IsFinite(outer) || inner < 0 || outer <= 0 || outer >= MathF.PI / 2 || inner > outer)
            throw new ArgumentOutOfRangeException(nameof(inner),"Require 0 <= inner <= outer < pi/2, outer > 0.");
        _innerAngle = inner; _outerAngle = outer;
    }
}
