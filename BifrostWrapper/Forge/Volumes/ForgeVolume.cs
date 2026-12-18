using IgdrasilEngine.Engine.Mathematics.Matrices;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>A spatial instance of a Rune medium, captured when a volume pass records.</summary>
public sealed class ForgeVolume(uint id, FMatrix4x4 transform, BoundingSphere bounds, RuneMediumInstance medium)
{
    /// <summary>Nonzero identity, unique among enabled volumes in the pass.</summary>
    public uint Id { get; } = id;
    /// <summary>Invertible affine transformation from medium-local coordinates into rendering world space.</summary>
    public FMatrix4x4 Transform { get; set; } = transform;
    /// <summary>Conservative limit of the medium's local support.</summary>
    public BoundingSphere Bounds { get; set; } = bounds;
    private ForgeRuneInstance? _instance;
    internal ForgeParameters? OwnerParameters => _instance?.OwnerParameters;
    private RuneMediumInstance _medium = medium;

    /// <summary>Creates a volume backed by an instance of the consuming pipeline.</summary>
    public static ForgeVolume FromInstance(uint id, FMatrix4x4 transform, BoundingSphere bounds, ForgeRuneInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return new ForgeVolume(id, transform, bounds, instance.GetMedium()) { _instance = instance };
    }

    /// <summary>Associated implementation and instance row in the consuming shader.</summary>
    public RuneMediumInstance Medium
    {
        get => _instance?.GetMedium() ?? _medium;
        set { _instance = null; _medium = value; }
    }
    /// <summary>Controls whether this volume participates in interval generation.</summary>
    public bool Enabled { get; set; } = true;
}
