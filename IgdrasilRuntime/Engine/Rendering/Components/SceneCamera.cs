using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Mathematics.Vectors;
using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Rendering.Components;

/// <summary>A perspective screen camera looking down local -Z, using its entity's world transform.</summary>
[Serializable, LimitCount]
public sealed class SceneCamera : Component
{
    /// <summary>Ordered non-owning scene effects. Scene is original geometry, Previous is accumulated color, Output is the effect destination. Legacy terminal Window passes are redirected.</summary>
    [NonSerialized] public readonly ScenePostEffectCollection PostProcessing = new();
    /// <summary>Scene/effect target scale when post-processing is active. Final presentation uses the actual output resolution.</summary>
    [SerializableField] public float RenderScale = 1;
    /// <summary>Linear format of renderer-owned scene/effect ping-pong targets: Rgba8, Rgba16Float or Rgba32Float. External imports must declare the same format.</summary>
    [SerializableField] public ForgeRenderTargetColorFormat SceneColorFormat = ForgeRenderTargetColorFormat.Rgba8;
    /// <summary>Depth/stencil format of an explicitly allocated scene target.</summary>
    [SerializableField] public ForgeRenderTargetDepthFormat SceneDepthFormat = ForgeRenderTargetDepthFormat.Depth32FloatStencil8;
    /// <summary>Opt-in geometry MRT outputs after Color, in shader SV_Target order. Missing shader outputs are zero, including alpha/validity.</summary>
    [SerializableField] public List<SceneColorAttachment> SceneAttachments = [];
    /// <summary>Whether the camera can be selected.</summary>
    [SerializableField] public bool IsActive = true;
    /// <summary>Highest priority wins; equal priorities retain traversal order.</summary>
    [SerializableField] public int Priority;
    /// <summary>Vertical field of view in radians.</summary>
    [SerializableField] public float VerticalFieldOfView = 50 * MathF.PI / 180;
    /// <summary>Positive near clipping distance.</summary>
    [SerializableField] public float NearPlane = 0.1f;
    /// <summary>Far clipping distance, greater than NearPlane.</summary>
    [SerializableField] public float FarPlane = 100;
    /// <summary>Linear clear colour for the camera.</summary>
    [SerializableField] public FVector4 BackgroundColor = new(0.015f, 0.02f, 0.035f, 1);
}
