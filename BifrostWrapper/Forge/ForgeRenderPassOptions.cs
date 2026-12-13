namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Independent load/store operations and clear values for one rendering pass.</summary>
public sealed record ForgeRenderPassOptions
{
    /// <summary>Optional complete ordered per-color operations. Empty uses ColorLoad/Store and the camera clear; named MRTs use transparent zero at secondary locations. SetView before BeginPass.</summary>
    public ForgeColorAttachmentOptions[] ColorAttachments { get; init; } = [];
    internal ForgeAttachmentLoadOperation LoadColor(int index) => ColorAttachments.Length == 0 ? ColorLoad : ColorAttachments[index].Load;
    internal ForgeAttachmentStoreOperation StoreColor(int index) => ColorAttachments.Length == 0 ? ColorStore : ColorAttachments[index].Store;
    /// <summary>Color load operation; clear color comes from ForgeView.</summary>
    public ForgeAttachmentLoadOperation ColorLoad { get; init; } = ForgeAttachmentLoadOperation.Clear;
    /// <summary>Depth load operation.</summary>
    public ForgeAttachmentLoadOperation DepthLoad { get; init; } = ForgeAttachmentLoadOperation.Clear;
    /// <summary>Stencil load operation.</summary>
    public ForgeAttachmentLoadOperation StencilLoad { get; init; } = ForgeAttachmentLoadOperation.Clear;
    /// <summary>Whether color remains available after the pass.</summary>
    public ForgeAttachmentStoreOperation ColorStore { get; init; } = ForgeAttachmentStoreOperation.Store;
    /// <summary>Whether depth remains available after the pass.</summary>
    public ForgeAttachmentStoreOperation DepthStore { get; init; } = ForgeAttachmentStoreOperation.Store;
    /// <summary>Whether stencil remains available after the pass.</summary>
    public ForgeAttachmentStoreOperation StencilStore { get; init; } = ForgeAttachmentStoreOperation.Store;
    /// <summary>Depth clear value in [0,1]; use zero for reversed depth.</summary>
    public float ClearDepth { get; init; } = 1;
    /// <summary>Stencil clear value.</summary>
    public uint ClearStencil { get; init; }

    /// <inheritdoc />
    public bool Equals(ForgeRenderPassOptions? other) => other is not null && ColorLoad == other.ColorLoad && DepthLoad == other.DepthLoad && StencilLoad == other.StencilLoad && ColorStore == other.ColorStore && DepthStore == other.DepthStore && StencilStore == other.StencilStore && ClearDepth == other.ClearDepth && ClearStencil == other.ClearStencil && ColorAttachments.SequenceEqual(other.ColorAttachments);
    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode(); hash.Add(ColorLoad); hash.Add(DepthLoad); hash.Add(StencilLoad); hash.Add(ColorStore); hash.Add(DepthStore); hash.Add(StencilStore); hash.Add(ClearDepth); hash.Add(ClearStencil);
        foreach (var color in ColorAttachments) hash.Add(color); return hash.ToHashCode();
    }
    /// <summary>Validates operations and finite clear depth.</summary>
    public void Validate()
    {
        if (ColorAttachments.Length > 8) throw new ArgumentException("At most eight color operations are supported.");
        foreach (var color in ColorAttachments) { ArgumentNullException.ThrowIfNull(color); color.Validate(); }
        if (!Enum.IsDefined(ColorLoad) || !Enum.IsDefined(DepthLoad) || !Enum.IsDefined(StencilLoad)
            || !Enum.IsDefined(ColorStore) || !Enum.IsDefined(DepthStore) || !Enum.IsDefined(StencilStore))
            throw new ArgumentOutOfRangeException(nameof(ColorLoad));
        if (!float.IsFinite(ClearDepth) || ClearDepth < 0 || ClearDepth > 1) throw new ArgumentOutOfRangeException(nameof(ClearDepth));
    }
}
