namespace IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

/// <summary>Bounds external Slang execution, including stdout/stderr draining.</summary>
public sealed record VulkanSlangCompilerOptions
{
    /// <summary>Maximum execution time. Runtime defaults to two minutes; IDE callers can choose a shorter deadline.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);
}
