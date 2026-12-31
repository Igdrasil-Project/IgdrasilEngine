using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.InteropServices;
using System.Text.Json;
using IgdrasilEngine.Engine;
using IgdrasilEngine.Engine.Utils;
using IgdrasilEngine.Engine.Utils.Compression;
using IgdrasilManagedBootstrap;
using IgdrasilEngine.Engine.Authentication;

var baseDirectory = ResolveLaunchBaseDirectory();
var configuration = LoadConfiguration(baseDirectory);

var bundlePath = Path.Combine(baseDirectory, configuration.BundleFile);
var releaseKey = Authorize(configuration, baseDirectory);
var loadedAssemblies = LoadAssemblies(bundlePath, configuration.BundleEncrypted, releaseKey);
var assemblyMap = loadedAssemblies
    .Where(assembly => !string.IsNullOrWhiteSpace(assembly.GetName().Name))
    .ToDictionary(assembly => assembly.GetName().Name!, StringComparer.OrdinalIgnoreCase);

RegisterAssemblyResolver(assemblyMap, baseDirectory);

var entryAssembly = ResolveEntryAssembly(configuration, loadedAssemblies);
ApplyWindowOverrides(configuration);

if (TryRunGameLoader(configuration, entryAssembly))
    return;

var entryMethod = ResolveEntryMethod(configuration, entryAssembly);

var parameters = entryMethod.GetParameters();
var result = parameters.Length == 0
    ? entryMethod.Invoke(null, null)
    : entryMethod.Invoke(null, [args]);

if (result is Task task)
    await task;

static BootstrapConfiguration LoadConfiguration(string baseDirectory)
{
    var embedded = LoadEmbeddedConfiguration();
    var configPath = Path.Combine(baseDirectory, "managed-bootstrap.config.json");
    if (!File.Exists(configPath))
        return embedded;

    var json = File.ReadAllText(configPath);
    var fileConfiguration = JsonSerializer.Deserialize<BootstrapConfiguration>(json, new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true
    }) ?? throw new InvalidOperationException("Managed bootstrap configuration is invalid.");

    return MergeConfiguration(embedded, fileConfiguration);
}

static string ResolveLaunchBaseDirectory()
{
    const string launchBaseDirectoryEnv = "IGDRASIL_LAUNCH_BASE_DIRECTORY";
    var configuredBaseDirectory = Environment.GetEnvironmentVariable(launchBaseDirectoryEnv);
    if (!string.IsNullOrWhiteSpace(configuredBaseDirectory))
        return configuredBaseDirectory;

    var embeddedType = Assembly.GetExecutingAssembly().GetType("IgdrasilManagedBootstrap.EmbeddedBootstrapConfiguration");
    var relativePath = embeddedType?.GetProperty("LaunchBaseRelativePath", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string;
    return string.IsNullOrWhiteSpace(relativePath)
        ? AppContext.BaseDirectory
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, relativePath));
}

static BootstrapConfiguration LoadEmbeddedConfiguration()
{
    var bootstrapAssembly = Assembly.GetExecutingAssembly();
    var embeddedConfigurationType = bootstrapAssembly.GetType("IgdrasilManagedBootstrap.EmbeddedBootstrapConfiguration");
    var createMethod = embeddedConfigurationType?.GetMethod("Create", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

    return createMethod?.Invoke(null, null) as BootstrapConfiguration
           ?? new BootstrapConfiguration();
}

static BootstrapConfiguration MergeConfiguration(BootstrapConfiguration embedded, BootstrapConfiguration fileConfiguration)
{
    return new BootstrapConfiguration
    {
        BundleFile = string.IsNullOrWhiteSpace(fileConfiguration.BundleFile) ? embedded.BundleFile : fileConfiguration.BundleFile,
        BundleEncrypted = embedded.BundleEncrypted,
        Authentication = embedded.Authentication,
        SteamAppId = embedded.SteamAppId,
        SteamDepotId = embedded.SteamDepotId,
        EntryAssembly = string.IsNullOrWhiteSpace(fileConfiguration.EntryAssembly) ? embedded.EntryAssembly : fileConfiguration.EntryAssembly,
        WindowTitle = string.IsNullOrWhiteSpace(fileConfiguration.WindowTitle) ? embedded.WindowTitle : fileConfiguration.WindowTitle,
        WindowWidth = fileConfiguration.WindowWidth ?? embedded.WindowWidth,
        WindowHeight = fileConfiguration.WindowHeight ?? embedded.WindowHeight,
        GameLoaderType = string.IsNullOrWhiteSpace(fileConfiguration.GameLoaderType) ? embedded.GameLoaderType : fileConfiguration.GameLoaderType,
        EntryType = string.IsNullOrWhiteSpace(fileConfiguration.EntryType) ? embedded.EntryType : fileConfiguration.EntryType,
        EntryMethod = string.IsNullOrWhiteSpace(fileConfiguration.EntryMethod) ? embedded.EntryMethod : fileConfiguration.EntryMethod
    };
}

static void ApplyWindowOverrides(BootstrapConfiguration configuration)
{
    if (!string.IsNullOrWhiteSpace(configuration.WindowTitle))
        AppContext.SetData("Igdrasil.WindowTitle", configuration.WindowTitle);

    if (configuration.WindowWidth is int width && width > 0)
        AppContext.SetData("Igdrasil.WindowWidth", width);

    if (configuration.WindowHeight is int height && height > 0)
        AppContext.SetData("Igdrasil.WindowHeight", height);
}

static byte[]? Authorize(BootstrapConfiguration config, string directory)
{
    if (config.Authentication.Length == 0) return null;
    var options = JsonSerializer.Deserialize<ServerAuthenticationOptions>(Convert.FromBase64String(config.Authentication));
    if (options == null || options.Mode == ServerAuthenticationMode.Disabled) return null;
    options.Validate();
    using var steam = new SteamSession(directory);
    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 16384 };
    return LicenseClient.Authorize(options, config.SteamAppId, config.SteamDepotId, steam.Id, steam.Ticket,
        client, new ActivationStore());
}

static IReadOnlyList<Assembly> LoadAssemblies(string filePath, bool encrypted, byte[]? releaseKey)
{
    using var stream = encrypted ? OpenLauncherBundle() : File.OpenRead(filePath);
    using var content = releaseKey == null ? null : new MemoryStream(ReleaseContent.Open(releaseKey, stream, false));
    if (content != null)
    {
        var assetKey = new byte[32];
        content.ReadExactly(assetKey);
        AppContext.SetData(ReleaseContent.AssetKeySlot, assetKey);
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(releaseKey!);
    }
    using var dataStream = CompressionHelper.Decompress(content ?? stream, CompressionMethod.Brotli);
    using var reader = new BinaryReader(dataStream);

    var assemblyCount = reader.ReadInt32();
    var assemblies = new List<Assembly>(assemblyCount);
    for (var i = 0; i < assemblyCount; i++)
    {
        var size = reader.ReadInt32();
        var assemblyBytes = reader.ReadBytes(size);
        if (assemblyBytes.Length != size)
            throw new EndOfStreamException($"Assembly bundle is truncated while reading entry {i}.");

        assemblies.Add(Assembly.Load(assemblyBytes));
    }

    return assemblies;
}

static Stream OpenLauncherBundle()
{
    const string variable = "IGDRASIL_BUNDLE_STREAM";
    var source = Environment.GetEnvironmentVariable(variable)
        ?? throw new InvalidOperationException("Encrypted bundles require the native game launcher.");
    Environment.SetEnvironmentVariable(variable, null);
    if (OperatingSystem.IsWindows())
    {
        using var mapping = System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(
            source, System.IO.MemoryMappedFiles.MemoryMappedFileRights.Read);
        return mapping.CreateViewStream(0, 0, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read);
    }

    if (!OperatingSystem.IsLinux() || !int.TryParse(source, out var descriptor) || descriptor < 3)
        throw new InvalidOperationException("Invalid launcher bundle descriptor.");
    return new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(descriptor, true), FileAccess.Read);
}

static void RegisterAssemblyResolver(IReadOnlyDictionary<string, Assembly> assemblies, string baseDirectory)
{
    AssemblyLoadContext.Default.Resolving += (_, assemblyName) =>
    {
        return assemblyName.Name is not null && assemblies.TryGetValue(assemblyName.Name, out var assembly)
            ? assembly
            : null;
    };

    // Assembly.Load(byte[]) creates separate contexts. Native imports from these assemblies
    // must also be able to find the game's libraries when the apphost lives in runtime/.
    foreach (var context in assemblies.Values.Select(AssemblyLoadContext.GetLoadContext)
                 .Append(AssemblyLoadContext.Default).Distinct())
    {
        if (context is not null)
            context.ResolvingUnmanagedDll += (_, name) =>
            {
                var candidates = OperatingSystem.IsWindows()
                    ? new[] { name, name + ".dll" }
                    : new[] { name, name + ".so", "lib" + name + ".so" };
                foreach (var candidate in candidates)
                    if (NativeLibrary.TryLoad(Path.Combine(baseDirectory, candidate), out var handle)) return handle;
                return IntPtr.Zero;
            };
    }
}

static Assembly ResolveEntryAssembly(BootstrapConfiguration configuration, IReadOnlyList<Assembly> loadedAssemblies)
{
    if (string.IsNullOrWhiteSpace(configuration.EntryAssembly))
        throw new InvalidOperationException("Managed bootstrap configuration does not define an entry assembly.");

    return loadedAssemblies.FirstOrDefault(assembly =>
               string.Equals(assembly.GetName().Name, configuration.EntryAssembly, StringComparison.OrdinalIgnoreCase))
           ?? AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
               string.Equals(assembly.GetName().Name, configuration.EntryAssembly, StringComparison.OrdinalIgnoreCase))
           ?? throw new InvalidOperationException(
               $"Entry assembly '{configuration.EntryAssembly}' was not found in the bundled assemblies.");
}

static bool TryRunGameLoader(BootstrapConfiguration configuration, Assembly entryAssembly)
{
    var loaderTypes = entryAssembly.GetTypes()
        .Where(type =>
            typeof(IGameLoader).IsAssignableFrom(type)
            && type is { IsAbstract: false, IsInterface: false })
        .ToArray();

    if (loaderTypes.Length == 0)
        return false;

    Type loaderType;
    if (!string.IsNullOrWhiteSpace(configuration.GameLoaderType))
    {
        loaderType = loaderTypes.FirstOrDefault(type =>
                         string.Equals(type.FullName, configuration.GameLoaderType, StringComparison.Ordinal))
                     ?? throw new InvalidOperationException(
                         $"Configured game loader '{configuration.GameLoaderType}' was not found.");
    }
    else if (loaderTypes.Length == 1)
    {
        loaderType = loaderTypes[0];
    }
    else
    {
        var availableTypes = string.Join(", ", loaderTypes.Select(type => type.FullName));
        throw new InvalidOperationException(
            $"Multiple IGameLoader implementations were found. Configure gameLoaderType. Available: {availableTypes}");
    }

    var loader = Activator.CreateInstance(loaderType) as IGameLoader
        ?? throw new InvalidOperationException(
            $"Game loader '{loaderType.FullName}' could not be instantiated.");

    loader.Initialize();
    return true;
}

static MethodInfo ResolveEntryMethod(BootstrapConfiguration configuration, Assembly entryAssembly)
{
    if (!string.IsNullOrWhiteSpace(configuration.EntryType))
    {
        var entryType = entryAssembly.GetType(configuration.EntryType, throwOnError: true, ignoreCase: false)
            ?? throw new InvalidOperationException($"Entry type '{configuration.EntryType}' was not found.");
        var entryMethodName = string.IsNullOrWhiteSpace(configuration.EntryMethod)
            ? "Main"
            : configuration.EntryMethod;

        return entryType.GetMethod(entryMethodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
               ?? throw new InvalidOperationException(
                   $"Entry method '{configuration.EntryType}.{entryMethodName}' was not found.");
    }

    return entryAssembly.EntryPoint
           ?? throw new InvalidOperationException(
               $"Assembly '{entryAssembly.GetName().Name}' does not have an entry point.");
}
