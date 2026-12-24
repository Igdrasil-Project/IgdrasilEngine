using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.Rendering.Components;

/// <summary>Local light centered at the entity's world position.</summary>
[Serializable, LimitCount]
public class PointLight : SceneLight
{
    private float _range = 10;
    /// <summary>Finite positive influence range in world units.</summary>
    [SerializableField] public float Range
    {
        get => _range;
        set { if (!float.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(value)); _range = value; }
    }
}
