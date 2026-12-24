namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>GPU work recorded for a profiled Forge pass.</summary>
public enum ForgeGpuPassKind
{
    /// <summary>Raster geometry, fullscreen work or an implicit window pass.</summary>
    Graphics,
    /// <summary>Compute dispatch and its resource transitions.</summary>
    Compute
}
