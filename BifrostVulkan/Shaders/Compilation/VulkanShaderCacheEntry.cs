namespace IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

internal sealed record VulkanShaderCacheEntry(string Key, byte[] Code, string[] Warnings, string Checksum);
