using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.IO;
using YamlDotNet.RepresentationModel;

namespace IgdrasilEngine.Editor.Tools;

internal sealed class RuneShaderAssetImporter : IAssetImporter
{
    public bool CanImport(AssetImportContext context) => context.AssetType.Equals("shader", StringComparison.OrdinalIgnoreCase);

    public AssetImportResult Import(AssetImportContext context)
    {
        var definition = new RuneShaderDefinition(context.SourcePath);
        if (definition.IsAbstract) return new(null, definition.Name ?? context.CurrentName, "shader");

        var mode = GetCompilationMode(context);
        var compiler = mode switch
        {
            ShaderCompilationMode.Default => context.VulkanShaderCompiler,
            ShaderCompilationMode.Build => context.VulkanShaderCompiler ?? VulkanShaderCompilerLibraryFactory.CreateDefault(),
            _ => null
        };
        if (compiler is not null)
        {
            var compiled = VulkanShaderAssetPrecompiler.Compile(definition, context.SourcePath, compiler);
            return new(compiled, compiled.Name ?? context.CurrentName, "shader") { ShaderCompilation = mode };
        }
        if (mode == ShaderCompilationMode.Default && context.CompileShaders)
            throw new NotSupportedException("Rune shader packing requires a VulkanShaderCompiler for precompilation; the legacy OpenGL ShaderProgram importer is unavailable.");
        return new(definition, definition.Name ?? context.CurrentName, "shader") { ShaderCompilation = mode };
    }

    private static ShaderCompilationMode GetCompilationMode(AssetImportContext context)
    {
        var properties = context.Properties;
        var metadataPath = context.SourcePath + ".yml";
        if (File.Exists(metadataPath))
        {
            using var reader = File.OpenText(metadataPath);
            var yaml = new YamlStream();
            yaml.Load(reader);
            if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode metadata ||
                !metadata.Children.ContainsKey("ShaderCompilation"))
                throw new FormatException($"Expected ShaderCompilation in shader metadata '{metadataPath}'.");
            properties = metadata;
        }

        if (!properties.Children.TryGetValue("ShaderCompilation", out var node))
            return ShaderCompilationMode.Default;
        if (node is YamlScalarNode { Value: string value } &&
            Enum.GetNames<ShaderCompilationMode>().Contains(value, StringComparer.OrdinalIgnoreCase))
            return Enum.Parse<ShaderCompilationMode>(value, ignoreCase: true);
        throw new FormatException($"Invalid ShaderCompilation for '{context.SourcePath}'. Expected Default, Build, Startup, or OnDemand.");
    }
}