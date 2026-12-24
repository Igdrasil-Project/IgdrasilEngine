using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>A conservative sphere specified in the medium's local coordinates.</summary>
/// <param name="Center">Finite local center.</param>
/// <param name="Radius">Positive finite radius in local units.</param>
public readonly record struct BoundingSphere(FVector3 Center, float Radius);
