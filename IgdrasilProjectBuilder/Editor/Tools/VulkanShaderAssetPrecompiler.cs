using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

namespace IgdrasilEngine.Editor.Tools;

/// <summary>Compiles Rune shader assets to Forge SPIR-V during packaging.</summary>
public static class VulkanShaderAssetPrecompiler
{
    /// <summary>Compiles all stages while retaining the Rune pass plan and material metadata.</summary>
    public static SpirVShaderDefinition Compile(string path, IShaderCompilerLibrary compiler) =>
        Compile(new RuneShaderDefinition(path), path, compiler);

    internal static SpirVShaderDefinition Compile(RuneShaderDefinition definition, string path, IShaderCompilerLibrary compiler)
    {
        var materialCompiler = new ForgeMaterialCompiler(compiler, new ShaderCompilationTarget("Vulkan", ShaderArtifactFormat.SpirV));
        return materialCompiler.Precompile(definition, Path.GetDirectoryName(Path.GetFullPath(path)));
    }
}
