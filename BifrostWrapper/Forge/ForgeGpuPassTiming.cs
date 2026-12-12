namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>One logical Rune pass or a manually recorded native pass.</summary>
/// <param name="Name">Pass label, qualified by invocation key in a composed schedule.</param>
/// <param name="PassIndex">Zero-based recorded timing order.</param>
/// <param name="Kind">Graphics or compute.</param>
/// <param name="Width">Actual output width.</param>
/// <param name="Height">Actual output height.</param>
/// <param name="DurationMilliseconds">GPU timestamp interval; it is not CPU elapsed time or exclusive occupancy.</param>
public sealed record ForgeGpuPassTiming(string Name, uint PassIndex, ForgeGpuPassKind Kind,
    uint Width, uint Height, double DurationMilliseconds);
