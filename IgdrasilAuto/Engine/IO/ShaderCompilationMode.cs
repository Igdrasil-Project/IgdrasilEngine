namespace IgdrasilEngine.Engine.IO;

/// <summary>Controls when a packaged Rune shader is compiled for Forge.</summary>
public enum ShaderCompilationMode
{
    /// <summary>Use the project build setting, or warm editable shaders at startup.</summary>
    Default,
    /// <summary>Store SPIR-V produced by the packager.</summary>
    Build,
    /// <summary>Store editable Rune and compile it during startup.</summary>
    Startup,
    /// <summary>Store editable Rune and compile it on first use.</summary>
    OnDemand
}
