using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;

namespace IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

internal sealed class VulkanShaderDiskCache(string? directory)
{
    private IEnumerable<string> Directories => directory is not null ? [Path.GetFullPath(directory)] :
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IgdrasilEngine", "Shaders-v1"),
            Path.Combine(AppContext.BaseDirectory, ".cache", "igdrasil-shaders-v1")
        ];

    internal static string? Key(ShaderCompilationRequest request, string compiler)
    {
        if (request.Target.EmitDebugInformation || !File.Exists(compiler)) return null;
        try
        {
            var sourcePath = request.SourcePath;
            var readsFile = !string.IsNullOrWhiteSpace(sourcePath) && File.Exists(sourcePath);
            var fileContents = readsFile ? File.ReadAllBytes(sourcePath!) : null;
            var source = fileContents is not null ? Encoding.UTF8.GetString(fileContents) : request.SourceCode;
            if (string.IsNullOrWhiteSpace(source)) return null;

            // Search directories only affect stages that resolve external source or inspect the environment.
            var preprocessedSource = Regex.Replace(source, @"\\\r?\n", "");
            if (Regex.IsMatch(preprocessedSource,
                    @"\b(include|include_next|__include|import|__import|__has_include(?:_next)?|__FILE__|__DATE__|__TIME__|__TIMESTAMP__)\b|##",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;

            compiler = Path.GetFullPath(compiler);
            var key = new StringBuilder("Igdrasil-Slang-v2\n");
            key.AppendLine(request.Stage.Type.ToString()).AppendLine(request.EntryPoint).AppendLine(request.Target.Profile)
                .AppendLine(request.Target.Optimize.ToString()).AppendLine(request.Target.PreferredFormat.ToString())
                .AppendLine(readsFile ? Path.GetFullPath(sourcePath!) : null)
                .AppendLine(Convert.ToHexString(SHA256.HashData(fileContents ?? Encoding.UTF8.GetBytes(source))));
            // Fingerprint the installed toolchain without reading hundreds of MiB of DLLs on every startup.
            var bin = Path.GetDirectoryName(compiler)!; var lib = Path.GetFullPath(Path.Combine(bin,"..","lib"));
            var files = new List<string> { compiler };
            files.AddRange(Directory.EnumerateFiles(bin).Where(file => Path.GetFileName(file).Contains("slang",StringComparison.OrdinalIgnoreCase)));
            foreach (var module in Directory.EnumerateDirectories(bin,"slang-standard-module-*"))
                files.AddRange(Directory.EnumerateFiles(module,"*",SearchOption.AllDirectories));
            if (Directory.Exists(lib)) files.AddRange(Directory.EnumerateFiles(lib,"*",SearchOption.AllDirectories).Where(file => Path.GetFileName(file).Contains("slang",StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file)==".slang"));
            foreach (var file in files.Distinct().Order(StringComparer.Ordinal))
            {
                var info = new FileInfo(file);
                key.AppendLine($"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}");
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString())));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { return null; }
    }

    internal VulkanShaderCacheEntry? Read(string key)
    {
        foreach (var root in Directories)
        {
            try
            {
                var path = Path.Combine(root,key+".json");
                if (!File.Exists(path) || new FileInfo(path).Length > 64*1024*1024) continue;
                var entry = JsonSerializer.Deserialize<VulkanShaderCacheEntry>(File.ReadAllBytes(path));
                if (entry?.Key != key || entry.Code is not { Length: >= 20 } code || code.Length%4!=0 || BitConverter.ToUInt32(code,0)!=0x07230203 ||
                    entry.Warnings is null || entry.Warnings.Any(warning => warning is null) ||
                    entry.Checksum != Convert.ToHexString(SHA256.HashData(code))) continue;
                return entry;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException) { }
        }
        return null;
    }
    internal void Write(string key, byte[] code, IReadOnlyList<string> warnings)
    {
        var entry = new VulkanShaderCacheEntry(key,code,warnings.ToArray(),Convert.ToHexString(SHA256.HashData(code)));
        foreach (var root in Directories)
        {
            var temporary = Path.Combine(root,key+"."+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                Directory.CreateDirectory(root);
                File.WriteAllBytes(temporary,JsonSerializer.SerializeToUtf8Bytes(entry));
                File.Move(temporary,Path.Combine(root,key+".json"),true); return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }
}
