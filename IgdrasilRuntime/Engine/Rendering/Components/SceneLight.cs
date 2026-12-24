using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Rendering.Components;

/// <summary>Common scene-light properties. Capture on the rendering owner thread after ECS updates finish.</summary>
[Serializable]
public abstract class SceneLight : Component
{
    private FVector3 _color = FVector3.One;
    private float _intensity = 1;
    /// <summary>Whether this light contributes; inactive entities are also excluded.</summary>
    [SerializableField] public bool Enabled { get; set; } = true;
    /// <summary>Nonnegative finite linear RGB.</summary>
    [SerializableField] public FVector3 Color
    {
        get => _color;
        set
        {
            if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) || value.X < 0 || value.Y < 0 || value.Z < 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            _color = value;
        }
    }
    /// <summary>Nonnegative finite radiometric multiplier.</summary>
    [SerializableField] public float Intensity
    {
        get => _intensity;
        set { if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value)); _intensity = value; }
    }
}
