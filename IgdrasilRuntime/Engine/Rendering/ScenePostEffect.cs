using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Rendering;

/// <summary>One ordered, non-owning camera effect instance. Use a separate pipeline for independent parameters and local targets.</summary>
/// <param name="pipeline">Independent caller-owned effect pipeline.</param>
public sealed class ScenePostEffect(ForgeRenderPipeline pipeline)
{
    /// <summary>Caller-owned pipeline containing this effect's passes and private targets.</summary>
    public ForgeRenderPipeline Pipeline { get; } = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
    /// <summary>Disabled registrations are skipped without changing the accumulated image.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>
    /// Records input preparation once before this enabled effect executes. Receives the frame,
    /// the borrowed original scene target with stored opaque depth, and the camera view.
    /// </summary>
    /// <remarks>Leave graphics passes closed before returning. The renderer owns the scene target.</remarks>
    public Action<ForgeFrame, ForgeRenderTarget, ForgeView>? PrepareInputs { get; set; }
    /// <summary>Caller-owned extra external targets. Scene, Previous and Output are reserved renderer bindings.</summary>
    public Dictionary<string,ForgeRenderTarget> Targets { get; } = new(StringComparer.Ordinal);
    /// <summary>Explicit Texture2D property routes to color attachments of named imported targets, including original Scene color.</summary>
    public Dictionary<string,SceneEffectTextureInput> TextureInputs { get; } = new(StringComparer.Ordinal);
}
