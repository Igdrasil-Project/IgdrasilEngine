using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;

namespace IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

/// <summary>
/// Compiles Slang shader stages for Vulkan by invoking an external <c>slangc</c> tool.
/// </summary>
public sealed class VulkanSlangShaderCompiler : IShaderCompiler
{
    private readonly string _compilerPath;
    private readonly Action? _compilationWait;
    private readonly VulkanShaderDiskCache? _cache;
    private readonly VulkanSlangCompilerOptions _options;
    private long _cacheHits, _compilerInvocations;
    /// <summary>Number of validated persistent cache hits on this compiler instance.</summary>
    public long CacheHits => Interlocked.Read(ref _cacheHits);
    /// <summary>Number of external compiler launch attempts on this compiler instance.</summary>
    public long CompilerInvocations => Interlocked.Read(ref _compilerInvocations);

    /// <summary>
    /// Initializes a new Vulkan Slang compiler wrapper.
    /// </summary>
    /// <param name="compilerPath">The path to the <c>slangc</c> executable.</param>
    public VulkanSlangShaderCompiler(string compilerPath = "slangc") : this(compilerPath,null) { }
    /// <summary>Creates a compiler with cooperative wait callbacks and optional persistent SPIR-V caching.</summary>
    /// <param name="compilerPath">Slang executable.</param>
    /// <param name="compilationWait">Called on the calling thread while waiting; exceptions cancel the compiler process.</param>
    /// <param name="cacheDirectory">Explicit cache root, or null for application-local/per-user defaults.</param>
    /// <param name="cacheEnabled">Whether self-contained, non-debug stages may use the persistent cache.</param>
    public VulkanSlangShaderCompiler(string compilerPath, Action? compilationWait, string? cacheDirectory = null, bool cacheEnabled = true)
        : this(compilerPath,compilationWait,cacheDirectory,cacheEnabled,new VulkanSlangCompilerOptions()) { }

    /// <summary>Creates a compiler with a bounded process lifetime and cooperative caller-thread callbacks.</summary>
    public VulkanSlangShaderCompiler(string compilerPath, Action? compilationWait, string? cacheDirectory, bool cacheEnabled, VulkanSlangCompilerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Timeout <= TimeSpan.Zero || options.Timeout > TimeSpan.FromHours(1)) throw new ArgumentOutOfRangeException(nameof(options));
        _options = options;
        _compilerPath = string.IsNullOrWhiteSpace(compilerPath)
            ? throw new ArgumentException("Compiler path is required.", nameof(compilerPath))
            : compilerPath;
        _compilationWait = compilationWait;
        _cache = cacheEnabled ? new VulkanShaderDiskCache(cacheDirectory) : null;
    }

    /// <inheritdoc />
    public string Name => "Vulkan Slang";

    /// <inheritdoc />
    public string BackendName => "Vulkan";

    /// <inheritdoc />
    public int Priority => 200;

    /// <inheritdoc />
    public bool CanCompile(ShaderCompilationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.BackendName.Equals(BackendName, StringComparison.OrdinalIgnoreCase)
               && request.Language == ShaderSourceLanguage.Slang;
    }

    /// <inheritdoc />
    public ShaderCompilationResult Compile(ShaderCompilationRequest request)
        => Compile(request,CancellationToken.None);

    /// <summary>Compiles a stage; cancelling terminates the external compiler process tree and releases temporary files.</summary>
    public ShaderCompilationResult Compile(ShaderCompilationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!CanCompile(request))
        {
            throw new ShaderCompilationException(
                $"Compiler '{Name}' cannot compile backend '{request.BackendName}' with language '{request.Language}'.");
        }

        var compilerPath = ResolveCompilerPath(_compilerPath);
        var key = _cache is null ? null : VulkanShaderDiskCache.Key(request, compilerPath);
        if (key is not null && _cache!.Read(key) is { } cached)
        { Interlocked.Increment(ref _cacheHits); _compilationWait?.Invoke(); return Result(cached.Code,cached.Warnings); }
        var tempRoot = Path.Combine(Path.GetTempPath(), "bifrost-shaders", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            var sourcePath = PrepareSourceFile(request, tempRoot);
            var outputPath = Path.Combine(tempRoot, $"{request.Stage.Type}.spv");
            using var process = CreateProcess(request, compilerPath, sourcePath, outputPath);
            _compilationWait?.Invoke();

            try
            {
                Interlocked.Increment(ref _compilerInvocations); process.Start();
            }
            catch (Win32Exception ex)
            {
                throw new ShaderCompilationException(
                    "Unable to start 'slangc'. Install Slang or provide an explicit compiler path when constructing VulkanSlangShaderCompiler.",
                    ex);
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(_options.Timeout);
            using var execution = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,timeout.Token);
            try
            {
                while (!process.WaitForExit(16))
                { execution.Token.ThrowIfCancellationRequested(); _compilationWait?.Invoke(); }
                // A descendant can inherit the pipes even after the compiler exits.
                Task.WhenAll(outputTask,errorTask).WaitAsync(execution.Token).GetAwaiter().GetResult();
            }
            catch (Exception failure)
            {
                try { if (!process.HasExited) { process.Kill(true); process.WaitForExit(5000); } }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception) { }
                if (failure is OperationCanceledException && !cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
                {
                    try { Task.WhenAll(outputTask,errorTask).WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult(); }
                    catch(Exception drainError) when(drainError is TimeoutException or IOException or ObjectDisposedException) { }
                    var partialOutput=outputTask.IsCompletedSuccessfully ? outputTask.Result : "";
                    var partialError=errorTask.IsCompletedSuccessfully ? errorTask.Result : "";
                    throw new ShaderCompilationException($"Slang compilation timed out after {_options.Timeout.TotalSeconds:g} seconds for '{request.GetSourceIdentifier()}'.\n{partialOutput}\n{partialError}".TrimEnd(),failure);
                }
                throw;
            }
            var standardOutput = outputTask.GetAwaiter().GetResult();
            var standardError = errorTask.GetAwaiter().GetResult();

            if (process.ExitCode != 0)
            {
                throw new ShaderCompilationException(
                    $"Slang compilation failed for '{request.GetSourceIdentifier()}'.{Environment.NewLine}{standardOutput}{Environment.NewLine}{standardError}".Trim());
            }

            if (!File.Exists(outputPath))
                throw new ShaderCompilationException($"Slang compiler did not produce output for '{request.GetSourceIdentifier()}'.");

            var code = File.ReadAllBytes(outputPath);
            var warnings = CollectWarnings(standardOutput, standardError);
            // An editor may update an external stage while the compiler is running.
            if (key is not null && (string.IsNullOrWhiteSpace(request.SourcePath) ||
                key == VulkanShaderDiskCache.Key(request, compilerPath)))
                _cache!.Write(key, code, warnings);
            return Result(code,warnings);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, true);
        }
        ShaderCompilationResult Result(byte[] code, IReadOnlyList<string> warnings)
        {
            var artifact = new CompiledShaderArtifact(
                request.Stage.Type,
                ShaderArtifactFormat.SpirV,
                code,
                request.EntryPoint,
                BackendName,
                Name,
                request.Target.Profile ?? VulkanShaderCompilationProfiles.SpirV);

            return new ShaderCompilationResult(Name, request.Target, [artifact], warnings);
        }
    }

    private static Process CreateProcess(ShaderCompilationRequest request, string compilerPath, string sourcePath, string outputPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = compilerPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        if (OperatingSystem.IsLinux() && Path.IsPathRooted(startInfo.FileName))
        {
            var compilerDirectory = Path.GetDirectoryName(startInfo.FileName)!;
            var libraryDirectory = Path.GetFullPath(Path.Combine(compilerDirectory, "..", "lib"));
            startInfo.Environment["LD_LIBRARY_PATH"] = string.Join(Path.PathSeparator,
                new[] { libraryDirectory, compilerDirectory, Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") }
                    .Where(path => !string.IsNullOrWhiteSpace(path)));
        }
        if (Path.IsPathRooted(startInfo.FileName))
        {
            var compilerDirectory = Path.GetDirectoryName(startInfo.FileName)!;
            foreach (var root in new[] { compilerDirectory, Path.GetFullPath(Path.Combine(compilerDirectory, "..", "lib")) })
            {
                if (!Directory.Exists(root)) continue;
                foreach (var moduleDirectory in Directory.GetDirectories(root, "slang-standard-module-*"))
                {
                    startInfo.ArgumentList.Add("-I");
                    startInfo.ArgumentList.Add(moduleDirectory);
                }
            }
        }

        foreach (var directory in request.IncludeDirectories)
        {
            startInfo.ArgumentList.Add("-I");
            startInfo.ArgumentList.Add(directory);
        }
        startInfo.ArgumentList.Add("-target");
        startInfo.ArgumentList.Add("spirv");
        startInfo.ArgumentList.Add("-entry");
        startInfo.ArgumentList.Add(request.EntryPoint);
        startInfo.ArgumentList.Add("-stage");
        startInfo.ArgumentList.Add(MapStage(request.Stage.Type));

        if (!string.IsNullOrWhiteSpace(request.Target.Profile))
        {
            startInfo.ArgumentList.Add("-profile");
            startInfo.ArgumentList.Add(request.Target.Profile);
        }

        if (request.Target.EmitDebugInformation)
            startInfo.ArgumentList.Add("-g");

        if (!request.Target.Optimize)
            startInfo.ArgumentList.Add("-O0");

        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add(outputPath);
        startInfo.ArgumentList.Add(sourcePath);

        return new Process { StartInfo = startInfo };
    }

    private static string ResolveCompilerPath(string configuredPath)
    {
        if (configuredPath is not ("slangc" or "slangc.exe")) return configuredPath;
        var executable = OperatingSystem.IsWindows() ? "slangc.exe" : "slangc";
        var appDirectory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var directories = new[]
        {
            Environment.GetEnvironmentVariable("IGDRASIL_LAUNCH_BASE_DIRECTORY"),
            appDirectory,
            Path.GetFileName(appDirectory).Equals("runtime", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(appDirectory) : null,
            Directory.GetCurrentDirectory()
        };
        foreach (var directory in directories)
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            var packaged = Path.GetFullPath(Path.Combine(directory, "tools", "slang", "bin", executable));
            if (File.Exists(packaged)) return packaged;
            var adjacent = Path.GetFullPath(Path.Combine(directory, executable));
            if (File.Exists(adjacent)) return adjacent;
        }
        var sdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
        if (!string.IsNullOrWhiteSpace(sdk))
        {
            var sdkCompiler = Path.Combine(sdk, OperatingSystem.IsWindows() ? "Bin" : "bin", executable);
            if (File.Exists(sdkCompiler)) return Path.GetFullPath(sdkCompiler);
        }
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim('"'), executable);
            if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        }
        return configuredPath;
    }

    private static string PrepareSourceFile(ShaderCompilationRequest request, string tempRoot)
    {
        if (!string.IsNullOrWhiteSpace(request.SourcePath) && File.Exists(request.SourcePath))
            return request.SourcePath;

        if (string.IsNullOrWhiteSpace(request.SourceCode))
        {
            throw new ShaderCompilationException(
                $"Shader stage '{request.GetSourceIdentifier()}' does not provide source code or a valid source path.");
        }

        var extension = request.Language switch
        {
            ShaderSourceLanguage.Slang => ".slang",
            ShaderSourceLanguage.Glsl => ".glsl",
            _ => ".rune"
        };

        var sourcePath = Path.Combine(tempRoot, $"source{extension}");
        File.WriteAllText(sourcePath, request.SourceCode, Encoding.UTF8);
        return sourcePath;
    }

    private static IReadOnlyList<string> CollectWarnings(string standardOutput, string standardError)
    {
        var warnings = new List<string>();

        if (!string.IsNullOrWhiteSpace(standardOutput))
            warnings.Add(standardOutput.Trim());

        if (!string.IsNullOrWhiteSpace(standardError))
            warnings.Add(standardError.Trim());

        return warnings;
    }

    private static string MapStage(ShaderType stage) => stage switch
    {
        ShaderType.VertexShader => "vertex",
        ShaderType.FragmentShader => "fragment",
        ShaderType.GeometryShader => "geometry",
        ShaderType.TessControlShader => "hull",
        ShaderType.TessEvaluationShader => "domain",
        ShaderType.ComputeShader => "compute",
        _ => throw new ShaderCompilationException($"Stage '{stage}' is not supported by the Vulkan Slang compiler.")
    };
}
