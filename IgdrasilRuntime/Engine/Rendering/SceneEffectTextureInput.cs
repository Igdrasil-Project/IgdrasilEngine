namespace IgdrasilEngine.Engine.Rendering;

/// <summary>Routes a named imported target's color attachment into a Rune texture property.</summary>
/// <param name="Target">Scene, Previous, or an explicitly supplied custom external input. Output cannot be sampled.</param>
/// <param name="ColorIndex">Zero-based attachment index.</param>
public sealed record SceneEffectTextureInput(string Target, uint ColorIndex = 0);
