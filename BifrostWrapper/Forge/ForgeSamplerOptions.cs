using IgdrasilEngine.Engine.Attributes;
namespace IgdrasilEngine.Engine.Bifrost.Forge;
/// <summary>Independent immutable sampled-view settings. Integer views require Nearest.</summary>
public sealed record ForgeSamplerOptions
{
    /// <summary>Minification/magnification/mipmap filter for this view.</summary>
    [SerializableField] public ForgeSamplerFilter Filter { get; init; } = ForgeSamplerFilter.Linear;
    /// <summary>Horizontal addressing.</summary>
    [SerializableField] public ForgeSamplerAddressMode AddressU { get; init; } = ForgeSamplerAddressMode.ClampToEdge;
    /// <summary>Vertical addressing.</summary>
    [SerializableField] public ForgeSamplerAddressMode AddressV { get; init; } = ForgeSamplerAddressMode.ClampToEdge;
}
