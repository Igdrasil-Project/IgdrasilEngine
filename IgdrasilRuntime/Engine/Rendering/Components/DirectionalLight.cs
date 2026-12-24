using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.Rendering.Components;

/// <summary>Infinite light traveling along the normalized entity world -Z axis; no range attenuation.</summary>
[Serializable, LimitCount]
public sealed class DirectionalLight : SceneLight;
