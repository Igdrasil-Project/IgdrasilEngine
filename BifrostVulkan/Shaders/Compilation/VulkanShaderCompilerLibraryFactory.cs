using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;

namespace IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

/// <summary>
/// Creates default Vulkan shader compiler libraries.
/// </summary>
public static class VulkanShaderCompilerLibraryFactory
{
    /// <summary>Creates Forge's runtime Rune/Slang material compiler targeting Vulkan SPIR-V.</summary>
    /// <param name="slangCompilerPath">Explicit executable, or null to search the packaged compiler, VULKAN_SDK and PATH.</param>
    /// <returns>A compiler service reusable across material creations.</returns>
    public static ForgeMaterialCompiler CreateForgeCompiler(string? slangCompilerPath = null) =>
        CreateForgeCompiler(null,slangCompilerPath);
    /// <summary>Creates a runtime compiler with an owner-thread loading pump and optional disk cache configuration.</summary>
    /// <param name="compilationWait">Callback while Slang runs, e.g. GameApplication.PumpLoadingFrame.</param>
    /// <param name="slangCompilerPath">Compiler executable, or null for automatic discovery.</param>
    /// <param name="cacheDirectory">Explicit cache directory, or null for automatic writable roots.</param>
    /// <param name="cacheEnabled">Enables persistent caching of self-contained non-debug stages.</param>
    /// <returns>A Forge material compiler.</returns>
    public static ForgeMaterialCompiler CreateForgeCompiler(Action? compilationWait, string? slangCompilerPath, string? cacheDirectory = null, bool cacheEnabled = true)
    {
        return new ForgeMaterialCompiler(CreateDefault(slangCompilerPath ?? "slangc",compilationWait,cacheDirectory,cacheEnabled), new ShaderCompilationTarget("Vulkan", ShaderArtifactFormat.SpirV));
    }

    /// <summary>
    /// Creates the default Vulkan compiler library.
    /// </summary>
    /// <returns>The configured compiler library.</returns>
    public static IShaderCompilerLibrary CreateDefault() =>
        CreateDefault("slangc");

    /// <summary>
    /// Creates the default Vulkan compiler library with an explicit Slang compiler path.
    /// </summary>
    /// <param name="slangCompilerPath">The path to the <c>slangc</c> executable.</param>
    /// <returns>The configured compiler library.</returns>
    public static IShaderCompilerLibrary CreateDefault(string slangCompilerPath) => CreateDefault(slangCompilerPath,null);
    /// <summary>Creates the Vulkan registry with cache configuration and a cooperative external-compiler wait callback.</summary>
    /// <param name="slangCompilerPath">Slang executable.</param>
    /// <param name="compilationWait">Optional caller-thread loading pump.</param>
    /// <param name="cacheDirectory">Explicit cache directory, or null for automatic roots.</param>
    /// <param name="cacheEnabled">Whether persistent cache is enabled.</param>
    /// <returns>The compiler registry.</returns>
    public static IShaderCompilerLibrary CreateDefault(string slangCompilerPath, Action? compilationWait, string? cacheDirectory = null, bool cacheEnabled = true)
    {
        var slangCompiler = new VulkanSlangShaderCompiler(slangCompilerPath,compilationWait,cacheDirectory,cacheEnabled);
        return new ShaderCompilerLibrary(
        [
            new SpirVShaderCompiler(),
            slangCompiler,
            new VulkanRuneShaderCompiler(slangCompiler: slangCompiler)
        ]);
    }
}
