using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.SceneManagement;

/// <summary>Scene-wide environment settings, separate from positional light entities.</summary>
[Serializable]
public sealed class SceneEnvironment
{
    private FVector3 _ambientColor = FVector3.One;
    private float _ambientIntensity;
    /// <summary>Finite nonnegative linear RGB ambient color.</summary>
    [SerializableField] public FVector3 AmbientColor
    {
        get => _ambientColor;
        set
        {
            if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) || value.X < 0 || value.Y < 0 || value.Z < 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            _ambientColor = value;
        }
    }
    /// <summary>Finite nonnegative ambient multiplier, default zero.</summary>
    [SerializableField] public float AmbientIntensity
    {
        get => _ambientIntensity;
        set { if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value)); _ambientIntensity = value; }
    }
}
