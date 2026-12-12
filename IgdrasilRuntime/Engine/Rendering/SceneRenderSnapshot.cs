using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Rendering;

/// <summary>CPU-side view of a scene; a missing camera means clear-only rendering.</summary>
/// <param name="View">Selected camera, or null.</param>
/// <param name="Items">Visible candidates, including components waiting for resources.</param>
public sealed record SceneRenderSnapshot(ForgeView? View, IReadOnlyList<SceneRenderItem> Items)
{
    /// <summary>Lights captured in the same owner-thread traversal as geometry and cameras.</summary>
    public SceneLightingSnapshot Lighting { get; init; } = SceneLightingSnapshot.Empty;
    /// <summary>Selected camera component, including its non-owning post-processing registrations.</summary>
    public Components.SceneCamera? Camera { get; init; }
}
