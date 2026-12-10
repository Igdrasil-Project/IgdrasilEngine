using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

namespace IgdrasilEngine.Editor.Tools;

internal sealed class RuneShaderAssetImporter : IAssetImporter
{
    public bool CanImport(AssetImportContext context) => context.AssetType.Equals("shader",StringComparison.OrdinalIgnoreCase);

    public AssetImportResult Import(AssetImportContext context)
    {
        if (context.VulkanShaderCompiler is not null)
        {
            var compiled = VulkanShaderAssetPrecompiler.Compile(context.SourcePath,context.VulkanShaderCompiler);
            return new(compiled,compiled.Name ?? context.CurrentName,"shader");
        }
        if (context.CompileShaders)
            throw new NotSupportedException("Rune shader packing requires a VulkanShaderCompiler for precompilation; the legacy OpenGL ShaderProgram importer is unavailable.");
        var definition = new RuneShaderDefinition(context.SourcePath);
        return new(definition,definition.Name ?? context.CurrentName,"shader");
    }
}
