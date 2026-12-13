namespace IgdrasilEngine.Engine.Rendering;

/// <summary>Routes a named imported target's color attachment into a Rune texture property.</summary>
/// <param name="Target">Scene, Previous, or an explicitly supplied custom external input. Output cannot be sampled.</param>
/// <param name="ColorIndex">Zero-based attachment index.</param>
/// <param name="ColorName">Optional target-local attachment name overriding ColorIndex.</param>
/// <param name="AvailabilityProperty">Optional Bool property; missing inputs bind a typed zero.</param>
public sealed record SceneEffectTextureInput(string Target, uint ColorIndex = 0, string? ColorName = null, string? AvailabilityProperty = null)
{
    /// <summary>Named attachment route. Supply a Bool property to make a missing attachment optional with a transparent-zero fallback.</summary>
    public SceneEffectTextureInput(string target, string colorName, string? availabilityProperty = null) : this(target,0,colorName,availabilityProperty) { }
}
