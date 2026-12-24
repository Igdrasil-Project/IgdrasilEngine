using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>A pass invocation in a deterministic composed schedule.</summary>
/// <param name="Invocation">Explicit pipeline invocation key, unrelated to target or pass names.</param>
/// <param name="Pass">Original Rune declaration.</param>
public sealed record ForgeScheduledPass(string Invocation, ShaderPassDefinition Pass)
{
    /// <summary>Qualified dependency identifier.</summary>
    public string Key => Invocation + "/" + Pass.Name;
}
