namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>How the directional cache reconstructs samples that are due for a refresh.</summary>
public enum ForgeVolumeCacheExpirationPolicy : uint
{
    /// <summary>Keep full weight until the texel is replaced.</summary>
    KeepUntilUpdated,
    /// <summary>Reduce the weight of samples older than the soft threshold.</summary>
    SoftExpiration,
    /// <summary>Reject samples when they reach the hard threshold.</summary>
    HardExpiration,
    /// <summary>Downweight aging samples and reject them at the hard threshold.</summary>
    AdaptiveExpiration
}
