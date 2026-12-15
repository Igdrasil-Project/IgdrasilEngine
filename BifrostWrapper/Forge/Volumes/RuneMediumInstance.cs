namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>References a linked Rune implementation and its instance data.</summary>
/// <param name="ImplementationId">ID declared by the shader's Implements ... At directive.</param>
/// <param name="InstanceIndex">Index interpreted by the consuming shader.</param>
public readonly record struct RuneMediumInstance(uint ImplementationId, uint InstanceIndex);
