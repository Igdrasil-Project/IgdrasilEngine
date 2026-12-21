namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Device-local writable uint storage. Initialize on GPU before reading.</summary>
public sealed class ForgeComputeBuffer : ForgeObject
{
    /// <summary>Number of 32-bit words available to RuneWork.</summary>
    public uint WordCount { get; }
    internal ForgeComputeBuffer(ulong handle, ForgeContext context, uint words) : base(handle, context) => WordCount = words;
}
