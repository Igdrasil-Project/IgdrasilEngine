namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>One non-owning pipeline invocation with captured object drawing callbacks.</summary>
/// <param name="Key">Stable explicit scheduling key.</param>
/// <param name="Pipeline">Existing pipeline; submit each instance at most once in a schedule.</param>
/// <param name="Objects">One callback per object for Scene passes; empty for effects.</param>
/// <param name="Texture">Optional default sampled color.</param>
public sealed record ForgeRenderSubmission(string Key, ForgeRenderPipeline Pipeline,
    IReadOnlyList<Action<ForgePassContext>> Objects, ForgeTexture? Texture = null)
{
    /// <summary>Explicit non-owning replacement for this invocation's Window destination; null presents to the window.</summary>
    public ForgeRenderTarget? WindowTarget { get; init; }
    /// <summary>Explicit imported target bindings. Keys must correspond to External On declarations.</summary>
    public IReadOnlyDictionary<string,ForgeRenderTarget>? Targets { get; init; }
}
