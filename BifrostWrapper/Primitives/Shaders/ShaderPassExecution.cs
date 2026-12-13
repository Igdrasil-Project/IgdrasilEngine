using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Serializable target, input bindings and scheduling for a Rune pass.</summary>
public sealed record ShaderPassExecution
{
    /// <summary>Complete optional per-color load/store/clear overrides.</summary>
    [SerializableField] public ForgeColorAttachmentOptions[] ColorAttachments { get; init; } = [];
    /// <summary>Additional typed texture-property routes evaluated separately for each pass.</summary>
    [SerializableField] public ShaderAttachmentInput[] TextureInputs { get; init; } = [];
    /// <summary>Execution scope; automatic preserves Scene batches and once-per-camera fullscreen/compute.</summary>
    [SerializableField] public ShaderPassScope Scope { get; init; }
    /// <summary>Optional predecessor pass name, or invocation-key/pass-name in a composed schedule. Dependencies override Order.</summary>
    [SerializableField] public string? After { get; init; }
    /// <summary>Named target, or Window for the acquired swapchain image.</summary>
    [SerializableField] public string Target { get; init; } = "Window";
    /// <summary>Ascending execution order; equal orders preserve declaration order.</summary>
    [SerializableField] public int Order { get; init; }
    /// <summary>Scene callback, fullscreen triangle or compute dispatch.</summary>
    [SerializableField] public ShaderPassDrawMode Draw { get; init; }
    /// <summary>Named target sampled at color binding 1, or null for the caller's texture.</summary>
    [SerializableField] public string? InputColor { get; init; }
    /// <summary>Zero-based input color attachment.</summary>
    [SerializableField] public uint InputColorIndex { get; init; }
    /// <summary>Named target sampled at depth binding 2.</summary>
    [SerializableField] public string? InputDepth { get; init; }
    /// <summary>Unsigned RG/RGBA attachment containing Object ID and Material ID in its first two channels.</summary>
    [SerializableField] public string? InputIds { get; init; }
    /// <summary>Zero-based attachment containing the ID pair.</summary>
    [SerializableField] public uint InputIdsIndex { get; init; }
    /// <summary>Load operation for every color attachment.</summary>
    [SerializableField] public ForgeAttachmentLoadOperation ColorLoad { get; init; } = ForgeAttachmentLoadOperation.Clear;
    /// <summary>Depth load operation.</summary>
    [SerializableField] public ForgeAttachmentLoadOperation DepthLoad { get; init; } = ForgeAttachmentLoadOperation.Clear;
    /// <summary>Stencil load operation.</summary>
    [SerializableField] public ForgeAttachmentLoadOperation StencilLoad { get; init; } = ForgeAttachmentLoadOperation.Clear;
    /// <summary>Color store operation.</summary>
    [SerializableField] public ForgeAttachmentStoreOperation ColorStore { get; init; } = ForgeAttachmentStoreOperation.Store;
    /// <summary>Depth store operation.</summary>
    [SerializableField] public ForgeAttachmentStoreOperation DepthStore { get; init; } = ForgeAttachmentStoreOperation.Store;
    /// <summary>Stencil store operation.</summary>
    [SerializableField] public ForgeAttachmentStoreOperation StencilStore { get; init; } = ForgeAttachmentStoreOperation.Store;
    /// <summary>Depth clear value in [0,1].</summary>
    [SerializableField] public float ClearDepth { get; init; } = 1;
    /// <summary>Stencil clear value.</summary>
    [SerializableField] public uint ClearStencil { get; init; }
    /// <summary>Compute color attachment written at storage binding 0.</summary>
    [SerializableField] public uint OutputColorIndex { get; init; }
    /// <summary>Ceils the output dimensions by Threads; otherwise uses GroupsX/Y/Z.</summary>
    [SerializableField] public bool DispatchAuto { get; init; } = true;
    /// <summary>Fixed dispatch group count X.</summary>
    [SerializableField] public uint GroupsX { get; init; } = 1;
    /// <summary>Fixed dispatch group count Y.</summary>
    [SerializableField] public uint GroupsY { get; init; } = 1;
    /// <summary>Fixed dispatch group count Z.</summary>
    [SerializableField] public uint GroupsZ { get; init; } = 1;
    /// <summary>Compute local group size X, injected into Rune main.</summary>
    [SerializableField] public uint ThreadsX { get; init; } = 8;
    /// <summary>Compute local group size Y.</summary>
    [SerializableField] public uint ThreadsY { get; init; } = 8;
    /// <summary>Compute local group size Z; automatic 2D dispatch requires one.</summary>
    [SerializableField] public uint ThreadsZ { get; init; } = 1;

    /// <inheritdoc />
    public bool Equals(ShaderPassExecution? other) => other is not null &&
        Scope == other.Scope &&
        After == other.After &&
        Target == other.Target &&
        Order == other.Order &&
        Draw == other.Draw &&
        InputColor == other.InputColor &&
        InputColorIndex == other.InputColorIndex &&
        InputDepth == other.InputDepth &&
        InputIds == other.InputIds &&
        InputIdsIndex == other.InputIdsIndex &&
        ColorLoad == other.ColorLoad &&
        DepthLoad == other.DepthLoad &&
        StencilLoad == other.StencilLoad &&
        ColorStore == other.ColorStore &&
        DepthStore == other.DepthStore &&
        StencilStore == other.StencilStore &&
        ClearDepth == other.ClearDepth &&
        ClearStencil == other.ClearStencil &&
        OutputColorIndex == other.OutputColorIndex &&
        DispatchAuto == other.DispatchAuto &&
        GroupsX == other.GroupsX &&
        GroupsY == other.GroupsY &&
        GroupsZ == other.GroupsZ &&
        ThreadsX == other.ThreadsX &&
        ThreadsY == other.ThreadsY &&
        ThreadsZ == other.ThreadsZ && TextureInputs.SequenceEqual(other.TextureInputs) && ColorAttachments.SequenceEqual(other.ColorAttachments);
    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Scope);
        hash.Add(After);
        hash.Add(Target);
        hash.Add(Order);
        hash.Add(Draw);
        hash.Add(InputColor);
        hash.Add(InputColorIndex);
        hash.Add(InputDepth);
        hash.Add(InputIds);
        hash.Add(InputIdsIndex);
        hash.Add(ColorLoad);
        hash.Add(DepthLoad);
        hash.Add(StencilLoad);
        hash.Add(ColorStore);
        hash.Add(DepthStore);
        hash.Add(StencilStore);
        hash.Add(ClearDepth);
        hash.Add(ClearStencil);
        hash.Add(OutputColorIndex);
        hash.Add(DispatchAuto);
        hash.Add(GroupsX);
        hash.Add(GroupsY);
        hash.Add(GroupsZ);
        hash.Add(ThreadsX);
        hash.Add(ThreadsY);
        hash.Add(ThreadsZ);
        foreach (var input in TextureInputs) hash.Add(input);
        foreach (var color in ColorAttachments) hash.Add(color);
        return hash.ToHashCode();
    }

    /// <summary>Creates explicit pass load/store settings.</summary>
    /// <returns>Pass options consumed by ForgeFrame.BeginPass.</returns>
    public ForgeRenderPassOptions ToPassOptions() => new()
    {
        ColorAttachments = ColorAttachments, ColorLoad = ColorLoad, DepthLoad = DepthLoad, StencilLoad = StencilLoad,
        ColorStore = ColorStore, DepthStore = DepthStore, StencilStore = StencilStore,
        ClearDepth = ClearDepth, ClearStencil = ClearStencil
    };
}
