namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Timestamp capabilities of the window's graphics queue.</summary>
/// <param name="ValidBits">Valid low bits of each GPU timestamp; zero means unsupported.</param>
/// <param name="PeriodNanoseconds">Nanoseconds represented by one timestamp tick.</param>
public sealed record ForgeGpuTimestampSupport(uint ValidBits, double PeriodNanoseconds)
{
    /// <summary>Whether this queue supports finite positive-period GPU timestamps.</summary>
    public bool IsSupported => ValidBits is > 0 and <= 64 && double.IsFinite(PeriodNanoseconds) && PeriodNanoseconds > 0;
}
