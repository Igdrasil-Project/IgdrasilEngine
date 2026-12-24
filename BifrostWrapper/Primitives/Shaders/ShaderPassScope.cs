namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Invocation scope, independent of graphics/fullscreen/compute draw mode.</summary>
public enum ShaderPassScope
{
    /// <summary>GeometryBatch for Scene draws; Camera for fullscreen and compute.</summary>
    Automatic,
    /// <summary>One invocation per submitted object, explicitly including fullscreen work.</summary>
    Object,
    /// <summary>One compatible geometry batch; never inferred from pass names.</summary>
    GeometryBatch,
    /// <summary>Once per pipeline invocation for this camera.</summary>
    Camera,
    /// <summary>Once per explicitly registered scene effect invocation.</summary>
    Scene
}
