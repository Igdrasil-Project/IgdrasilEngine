namespace IgdrasilEngine.Engine.Rendering;

/// <summary>Recorded camera routing diagnostic. Resource paths identify renderer, pipeline or caller ownership.</summary>
/// <param name="Instance">Ordered effect instance key, or Presentation.</param>
/// <param name="Pass">Recorded Rune pass name; empty for a disabled registration.</param>
/// <param name="Inputs">Actual sampled resources, including original depth and named texture routes.</param>
/// <param name="Output">Actual output resource; final presentation includes its source in Inputs.</param>
/// <param name="Enabled">False for a skipped registration.</param>
public sealed record SceneCompositionStep(string Instance, string Pass, IReadOnlyList<string> Inputs, string Output, bool Enabled = true);
