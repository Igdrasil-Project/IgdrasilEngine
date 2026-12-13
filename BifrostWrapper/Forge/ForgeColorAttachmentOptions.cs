using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>One output location's load/store and clear value. Integer attachments use ClearUint components exactly.</summary>
public sealed record ForgeColorAttachmentOptions
{
    /// <summary>How previous contents are handled.</summary>
    [SerializableField] public ForgeAttachmentLoadOperation Load { get; init; } = ForgeAttachmentLoadOperation.Clear;
    /// <summary>Whether subsequent passes may sample the contents.</summary>
    [SerializableField] public ForgeAttachmentStoreOperation Store { get; init; } = ForgeAttachmentStoreOperation.Store;
    /// <summary>Linear floating-point clear; defaults to transparent zero.</summary>
    [SerializableField] public FVector4 ClearColor { get; init; }
    /// <summary>First exact unsigned clear component.</summary>
    [SerializableField] public uint ClearUintX { get; init; }
    /// <summary>Second exact unsigned clear component.</summary>
    [SerializableField] public uint ClearUintY { get; init; }
    /// <summary>Third exact unsigned clear component.</summary>
    [SerializableField] public uint ClearUintZ { get; init; }
    /// <summary>Fourth exact unsigned clear component.</summary>
    [SerializableField] public uint ClearUintW { get; init; }
    /// <inheritdoc />
    public bool Equals(ForgeColorAttachmentOptions? other) => other is not null && Load == other.Load && Store == other.Store &&
        ClearColor.X == other.ClearColor.X && ClearColor.Y == other.ClearColor.Y && ClearColor.Z == other.ClearColor.Z && ClearColor.W == other.ClearColor.W &&
        ClearUintX == other.ClearUintX && ClearUintY == other.ClearUintY && ClearUintZ == other.ClearUintZ && ClearUintW == other.ClearUintW;
    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Load,Store,HashCode.Combine(ClearColor.X,ClearColor.Y,ClearColor.Z,ClearColor.W),ClearUintX,ClearUintY,ClearUintZ,ClearUintW);
    internal void Validate()
    {
        if ((ClearColor.X != 0 || ClearColor.Y != 0 || ClearColor.Z != 0 || ClearColor.W != 0) && (ClearUintX != 0 || ClearUintY != 0 || ClearUintZ != 0 || ClearUintW != 0)) throw new ArgumentException("Specify either floating-point or unsigned clear components, not both.");
        if (!Enum.IsDefined(Load) || !Enum.IsDefined(Store) || !float.IsFinite(ClearColor.X) || !float.IsFinite(ClearColor.Y) || !float.IsFinite(ClearColor.Z) || !float.IsFinite(ClearColor.W))
            throw new ArgumentException("Color attachment operations and clear values must be valid and finite.");
    }
}
