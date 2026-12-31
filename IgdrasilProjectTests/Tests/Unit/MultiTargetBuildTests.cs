using IgdrasilEngine.Editor.Build;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class MultiTargetBuildTests
{
    private string _root = null!;

    [TestCase("win-x64", true)]
    [TestCase("linux-x64", true)]
    [TestCase("win-x64", false)]
    [TestCase("linux-x64", false)]
    public async Task LauncherHeaderUsesDerivedBundleMaterialOnlyWhenEncrypted(string target, bool selfContained)
    {
        const string secret = "sample-secret-ключ";
        var fixture = Path.Combine(_root, "fixture");
        File.WriteAllBytes(fixture, [1]);
        Task<string> Header(string? password, uint? steamAppId = null, uint? depotId = null) => ProjectLauncherBuilder.BuildEmbeddedPayloadHeaderAsync(new()
        {
            SteamAppId = steamAppId,
            SteamDepotId = depotId,
            ProjectDirectory = _root, ProjectFilePath = "unused", OutputDirectory = _root,
            BootloaderName = "Game", EntryAssemblyName = "Bootstrap", BundleFileName = "game.pack",
            RuntimeIdentifier = target, SelfContained = selfContained, BundleSecret = password,
            BootstrapDllPath = fixture, BootstrapDepsJsonPath = fixture, BootstrapRuntimeConfigPath = fixture
        }, default);

        var encrypted = await Header(secret);
        var plain = await Header(null);
        var steam = await Header(secret, 1234567, 1234568);
        Assert.That(steam, Does.Contain("#define IGDRASIL_STEAM_DEPOT_ID 1234568u"));
        Assert.That(encrypted, Does.Not.Contain("IGDRASIL_STEAM_DEPOT_ID"));
        Assert.That(steam, Does.Contain("#define IGDRASIL_STEAM_APP_ID 1234567u").And.Not.Contain(secret));
        Assert.That(encrypted, Does.Not.Contain("IGDRASIL_STEAM_APP_ID"));
        Assert.ThrowsAsync<InvalidOperationException>(new Func<Task>(() => Header(secret, 0, 1234568)));
        Assert.ThrowsAsync<InvalidOperationException>(new Func<Task>(() => Header(secret, 1234567)));
        Assert.ThrowsAsync<InvalidOperationException>(new Func<Task>(() => Header(secret, 1234567, 0)));
        Assert.ThrowsAsync<InvalidOperationException>(new Func<Task>(() => Header(null, 1234567, 1234568)));
        Assert.That(encrypted, Does.Not.Contain(secret));
        Assert.That(encrypted, Does.Contain("#include \"composite_key.h\"").And.Contain("bundleIV[]"));
        Assert.That(encrypted, Does.Contain("inline KeyBytes<32> BuildBundleKey() noexcept"));
        var builders = Enumerable.Range(0, 16).Select(i => $"KeyBuilder{i}").ToArray();
        foreach (var builder in builders)
            Assert.That(encrypted, Does.Contain($"inline KeyBytes<32> {builder}() noexcept"));
        Assert.That(encrypted, Does.Contain($"static const volatile Builder builders[] = {{ {string.Join(", ", builders)} }};"));
        Assert.That(encrypted, Does.Match(@"return builders\[([0-9]|1[0-5])\]\(\);"));
        Assert.That(encrypted, Does.Contain("static const volatile unsigned char leaf16[]"));
        Assert.That(encrypted, Does.Contain("const auto k16 = ReadKeyLeaf(leaf16);"));
        Assert.That(encrypted, Does.Contain("const auto k1 = Xor(k2, k3);"));
        Assert.That(encrypted, Does.Not.Contain("constexpr auto& bundleKey"));
        Assert.That(encrypted, Does.Not.Match(@"[LR](Move|Shift)\(k\d+, 0\)"));
        Assert.That(plain, Does.Not.Contain("composite_key.h"));
        Assert.That(plain, Does.Not.Contain("BuildBundleKey").And.Not.Contain("IGDRASIL_ENCRYPTED_BUNDLE"));
        Assert.That(typeof(ManagedBootstrapBuildRequest).GetProperty("BundleSecret"), Is.Null);
    }

    [TestCase("json", """{"nodeGraph":[{"id":"pack-assets","parameters":{"custom":[true,1,"abc"],"shaderDefines":{"Demo":{"compute":{"SIZE":16}}}}}]}""")]
    [TestCase("yaml", "nodeGraph:\n  - id: pack-assets\n    parameters:\n      custom: [true, 1, abc]\n      shaderDefines: {Demo: {compute: {SIZE: 16}}}")]
    public void NodeParametersAreScopedAndIsolated(string extension, string content)
    {
        var path = Path.Combine(_root, "igdrasil.build." + extension);
        File.WriteAllText(path, content);
        var manifest = new ProjectBuildManifestLoader().Load(path)!;
        var graph = GameBuildGraphFactory.Create(nodeGraph: manifest.NodeGraph);
        var settings = graph.Nodes["pack-assets"].Parameters;
        Assert.That(settings["custom"]!.ToJsonString(), Is.EqualTo("[true,1,\"abc\"]"));
        Assert.That(settings["shaderDefines"]!["Demo"]!["compute"]!["SIZE"]!.ToJsonString(), Is.EqualTo("16"));
        Assert.That(graph.Nodes["build-project"].Parameters.Count, Is.Zero);
        settings.Clear();
        Assert.That(GameBuildGraphFactory.Create(nodeGraph: manifest.NodeGraph).Nodes["pack-assets"].Parameters.Count, Is.EqualTo(2));
    }

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "igdrasil-multibuild-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [TestCase("json", "{\"targets\":[\"win-x64\",\"linux-x64\"],\"wslDistribution\":\"Debian\",\"windowWidth\":1920}")]
    [TestCase("yaml", "targets: [win-x64, linux-x64]\nwslDistribution: Debian\nwindowWidth: 1920")]
    public void ManifestProducesIsolatedTargetsWithSharedOptions(string extension, string content)
    {
        File.WriteAllText(Path.Combine(_root, "igdrasil.build." + extension), content);
        var requests = new ProjectBuildPipeline().CreateBuildRequests(Request());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(requests.Select(request => request.RuntimeIdentifier), Is.EqualTo(new[] { "win-x64", "linux-x64" }));
            foreach (var request in requests)
            {
                Assert.That(request.StagingDirectory, Is.EqualTo(Path.Combine(_root, "staging", request.RuntimeIdentifier!)));
                Assert.That(request.DistributionDirectory, Is.EqualTo(Path.Combine(_root, "dist", request.RuntimeIdentifier!)));
                Assert.That(request.Configuration, Is.EqualTo("Debug"));
                Assert.That(request.WindowWidth, Is.EqualTo(1920));
                Assert.That(request.WslDistribution, Is.EqualTo("Debian"));
            }
            Assert.That(Directory.Exists(Path.Combine(_root, "dist")), Is.False);
        }
    }

    [Test]
    public void RequestTargetsOverrideManifest()
    {
        File.WriteAllText(Path.Combine(_root, "igdrasil.build.json"), "{\"targets\":[\"win-x64\",\"linux-x64\"]}");
        var requests = new ProjectBuildPipeline().CreateBuildRequests(Request(["linux-x64"]));
        Assert.That(requests.Select(request => request.RuntimeIdentifier), Is.EqualTo(new[] { "linux-x64" }));
    }

    [Test]
    public void OldManifestPreservesOutputDirectories()
    {
        File.WriteAllText(Path.Combine(_root, "igdrasil.build.json"), "{\"gameName\":\"ExistingGame\"}");
        var request = new ProjectBuildPipeline().CreateBuildRequests(Request()).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(request.RuntimeIdentifier, Is.Null);
            Assert.That(request.DistributionDirectory, Is.EqualTo(Path.Combine(_root, "dist")));
            Assert.That(request.StagingDirectory, Is.EqualTo(Path.Combine(_root, "staging")));
            Assert.That(request.GameName, Is.EqualTo("ExistingGame"));
        }
    }

    [TestCase("[]")]
    [TestCase("[\"linux-x64\",\"linux-x64\"]")]
    [TestCase("[\"linux-x64\",\"../dist\"]")]
    [TestCase("[\"\"]")]
    public void InvalidMatrixFailsBeforeCleaningOutput(string targets)
    {
        File.WriteAllText(Path.Combine(_root, "igdrasil.build.json"), "{\"targets\":" + targets + "}");
        var dist = Path.Combine(_root, "dist");
        Directory.CreateDirectory(dist);
        var sentinel = Path.Combine(dist, "existing.txt");
        File.WriteAllText(sentinel, "keep");
        Assert.ThrowsAsync<ArgumentException>(new Func<Task>(async () => await new ProjectBuildPipeline().BuildAsync(Request())));
        Assert.That(File.ReadAllText(sentinel), Is.EqualTo("keep"));
    }

    [TestCase("targets: linux-x64")]
    [TestCase("targets: [linux-x64, '']")]
    [TestCase("targets: [{id: linux-x64}]")]
    public void RejectsMalformedYamlTargets(string content)
    {
        File.WriteAllText(Path.Combine(_root, "igdrasil.build.yaml"), content);
        Assert.Throws<FormatException>(new Action(() => new ProjectBuildPipeline().CreateBuildRequests(Request())));
    }

    [Test]
    public async Task LinuxDeploymentCopiesSharedObjectsFromTargetSpecificPath()
    {
        var native = Path.Combine(_root, "native", "linux-x64", "Debug");
        Directory.CreateDirectory(native);
        File.WriteAllText(Path.Combine(native, "libBifrost.so"), "linux-bifrost");
        File.WriteAllText(Path.Combine(native, "libglfw.so.3"), "linux-glfw");
        var files = await ForgeRuntimeDeployment.CopyAsync(new ProjectBuildRequest
        {
            TargetProjectPath = Path.Combine(_root, "Game.csproj"), ProjectRoot = _root,
            StagingDirectory = Path.Combine(_root, "staging"), DistributionDirectory = Path.Combine(_root, "dist"),
            RuntimeIdentifier = "linux-x64", Configuration = "Debug",
            BifrostNativeLibraryPath = "native/$(RuntimeIdentifier)/$(Configuration)/$(NativeLibraryName)"
        });
        using (Assert.EnterMultipleScope())
        {
            Assert.That(files.Select(Path.GetFileName), Is.EquivalentTo(new[] { "libBifrost.so", "libglfw.so.3" }));
            Assert.That(File.ReadAllText(Path.Combine(_root, "dist", "libBifrost.so")), Is.EqualTo("linux-bifrost"));
        }
    }

    [Test]
    public async Task LinuxDeploymentUsesAutomaticOutputWhenManifestStillPointsToWindowsDll()
    {
        var windowsDirectory = Path.Combine(_root, "native", "Debug");
        Directory.CreateDirectory(windowsDirectory);
        var windowsLibrary = Path.Combine(windowsDirectory, "Bifrost.dll");
        File.WriteAllText(windowsLibrary, "windows-bifrost");
        var linuxDirectory = Path.Combine(_root, "Bifrost", "bin", "linux-x64", "Debug");
        Directory.CreateDirectory(linuxDirectory);
        File.WriteAllText(Path.Combine(linuxDirectory, "libBifrost.so"), "linux-bifrost");
        File.WriteAllText(Path.Combine(linuxDirectory, "libglfw.so.3"), "linux-glfw");

        var files = await ForgeRuntimeDeployment.CopyAsync(new ProjectBuildRequest
        {
            TargetProjectPath = Path.Combine(_root, "Game.csproj"), ProjectRoot = _root,
            StagingDirectory = Path.Combine(_root, "staging"), DistributionDirectory = Path.Combine(_root, "dist"),
            RuntimeIdentifier = "linux-x64", Configuration = "Debug",
            BifrostNativeLibraryPath = "native/$(Configuration)/Bifrost.dll"
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(files.Select(Path.GetFileName), Is.EquivalentTo(new[] { "libBifrost.so", "libglfw.so.3" }));
            Assert.That(File.ReadAllText(Path.Combine(_root, "dist", "libBifrost.so")), Is.EqualTo("linux-bifrost"));
            Assert.That(File.ReadAllText(windowsLibrary), Is.EqualTo("windows-bifrost"));
        }
    }

    [TestCase("json", """{"steamDrm":true,"steamAppId":16909060,"steamDepotId":84281096}""")]
    [TestCase("yaml", "steamDrm: true\nsteamAppId: 16909060\nsteamDepotId: 84281096")]
    public void SteamCheckCanBeDisabledWithoutChangingStandaloneKey(string extension, string manifest)
    {
        File.WriteAllText(Path.Combine(_root, "igdrasil.build." + extension), manifest);
        var pipeline = new ProjectBuildPipeline();
        var root = IgdrasilEngine.Engine.Utils.EncryptionHelper.AesCreateKey("fixture");
        var expected = System.Security.Cryptography.HMACSHA256.HashData(root, new byte[] { 4, 3, 2, 1, 8, 7, 6, 5, 1 });
        foreach (var request in pipeline.CreateBuildRequests(Request(["win-x64", "linux-x64"])))
            Assert.That(AssemblyBundleWriter.CreateBundleKey("fixture", request.BundleSteamAppId, request.BundleSteamDepotId), Is.EqualTo(expected));
        var disabled = pipeline.CreateBuildRequests(Request(steamDrm: false)).Single();
        Assert.That(disabled.SteamAppId, Is.EqualTo(16909060u));
        Assert.That(disabled.SteamDepotId, Is.EqualTo(84281096u));
        Assert.That(AssemblyBundleWriter.CreateBundleKey("fixture", disabled.BundleSteamAppId, disabled.BundleSteamDepotId), Is.EqualTo(root));
    }

    [Test]
    public void SteamDrmRequiresExplicitOptInAndAppId()
    {
        var pipeline = new ProjectBuildPipeline();
        Assert.That(pipeline.CreateBuildRequests(Request()).Single().SteamDrm, Is.False);
        var error = Assert.ThrowsAsync<InvalidOperationException>(
            new Func<Task>(() => pipeline.BuildAsync(Request(steamDrm: true))));
        Assert.That(error!.Message, Does.Contain("steamAppId"));
        File.WriteAllText(Path.Combine(_root, "igdrasil.build.json"), """{"steamDrm":true,"steamAppId":1234567}""");
        var missingDepot = Assert.ThrowsAsync<InvalidOperationException>(new Func<Task>(() => pipeline.BuildAsync(Request())));
        Assert.That(missingDepot!.Message, Does.Contain("steamDepotId"));
    }

    private ProjectBuildRequest Request(string[]? targets = null, bool? steamDrm = null) => new()
    {
        SteamDrm = steamDrm,
        TargetProjectPath = Path.Combine(_root, "Game.csproj"), ProjectRoot = _root,
        StagingDirectory = Path.Combine(_root, "staging"), DistributionDirectory = Path.Combine(_root, "dist"),
        Configuration = "Debug", Targets = targets
    };

    [TestCase("json", "{\"selfContained\":true,\"targets\":[\"win-x64\",\"linux-x64\"]}")]
    [TestCase("yaml", "selfContained: true\ntargets: [win-x64, linux-x64]")]
    public void PortableModeAppliesToEveryConfiguredTarget(string extension, string content)
    {
        File.WriteAllText(Path.Combine(_root, "igdrasil.build." + extension), content);
        var requests = new ProjectBuildPipeline().CreateBuildRequests(Request());
        Assert.That(requests, Has.All.Property(nameof(ProjectBuildRequest.SelfContained)).EqualTo(true));
        Assert.That(requests.Select(request => request.RuntimeIdentifier), Is.EqualTo(new[] { "win-x64", "linux-x64" }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ExplicitPortableOptionOverridesManifest(bool enabled)
    {
        File.WriteAllText(Path.Combine(_root, "igdrasil.build.json"), "{\"selfContained\":" + (!enabled).ToString().ToLowerInvariant() + "}");
        var request = new ProjectBuildPipeline().CreateBuildRequests(new ProjectBuildRequest
        {
            TargetProjectPath = Path.Combine(_root, "Game.csproj"), ProjectRoot = _root,
            StagingDirectory = Path.Combine(_root, "staging"), DistributionDirectory = Path.Combine(_root, "dist"),
            SelfContained = enabled
        }).Single();
        Assert.That(request.SelfContained, Is.EqualTo(enabled));
        Assert.That(request.RuntimeIdentifier, enabled
            ? Is.EqualTo(System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier)
            : Is.Null);
    }

    [Test]
    public void PortableModeIsDisabledByDefault()
    {
        var request = new ProjectBuildPipeline().CreateBuildRequests(Request()).Single();
        Assert.That(request.SelfContained, Is.False);
        Assert.That(request.RuntimeIdentifier, Is.Null);
    }

    [TestCase("json", "{\"bundleSlangCompiler\":false,\"slangDistributionDirectory\":\"tools/$(RuntimeIdentifier)\",\"targets\":[\"win-x64\",\"linux-x64\"]}")]
    [TestCase("yaml", "bundleSlangCompiler: false\nslangDistributionDirectory: tools/$(RuntimeIdentifier)\ntargets: [win-x64, linux-x64]")]
    public void SlangManifestSettingsArePreservedForEveryTarget(string extension, string content)
    {
        File.WriteAllText(Path.Combine(_root, "igdrasil.build." + extension), content);
        var requests = new ProjectBuildPipeline().CreateBuildRequests(Request());
        Assert.That(requests, Has.All.Property(nameof(ProjectBuildRequest.BundleSlangCompiler)).EqualTo(false));
        Assert.That(requests, Has.All.Property(nameof(ProjectBuildRequest.SlangDistributionDirectory)).EqualTo("tools/$(RuntimeIdentifier)"));
    }

    [Test]
    public async Task DistributionKeepsPrivateRuntimeEvenWhenLibraryNamesMatchBundledAssemblies()
    {
        var staging = Path.Combine(_root, "staging");
        var distribution = Path.Combine(_root, "dist");
        var runtime = Path.Combine(distribution, "runtime");
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(runtime);
        File.WriteAllText(Path.Combine(runtime, "System.Text.Json.dll"), "private-runtime");
        File.WriteAllText(Path.Combine(runtime, "IgdrasilManagedBootstrap.pdb"), "bootstrap-symbols");
        File.WriteAllText(Path.Combine(staging, "Game.dll"), "bundled-game");
        var request = new ProjectBuildRequest
        {
            TargetProjectPath = Path.Combine(_root, "Game.csproj"), ProjectRoot = _root,
            StagingDirectory = staging, DistributionDirectory = distribution,
            SelfContained = true, RuntimeIdentifier = "linux-x64", UseForgeRuntime = false
        };
        var context = new IgdrasilEngine.Editor.Build.Graph.BuildContext(request);
        context.SetArtifact("entry-assembly-name", "Game");
        context.SetArtifact("bootstrap-assembly-name", "IgdrasilManagedBootstrap");
        context.SetArtifact("bundled-assemblies", new[] { Path.Combine(staging, "Game.dll"), Path.Combine(staging, "System.Text.Json.dll") });

        await new IgdrasilEngine.Editor.Build.Nodes.CopyDistributionNode().ExecuteAsync(context);

        Assert.That(File.ReadAllText(Path.Combine(runtime, "System.Text.Json.dll")), Is.EqualTo("private-runtime"));
        Assert.That(File.ReadAllText(Path.Combine(runtime, "IgdrasilManagedBootstrap.pdb")), Is.EqualTo("bootstrap-symbols"));
        Assert.That(File.Exists(Path.Combine(distribution, "Game.dll")), Is.False);
    }

    [Test]
    [Platform("Win")]
    public void AssemblyBundleLeavesNativeDllsOutsideManagedPayload()
    {
        var input = Path.Combine(_root, "input");
        Directory.CreateDirectory(input);
        File.Copy(typeof(ProjectAssemblyBundler).Assembly.Location, Path.Combine(input, "Builder.dll"));
        var nativePath = Path.Combine(input, "coreclr.dll");
        File.Copy(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "coreclr.dll"), nativePath);

        var result = new ProjectAssemblyBundler().Bundle(new AssemblyBundleRequest
        {
            InputDirectory = input, OutputFilePath = Path.Combine(_root, "assemblies.pack"), Encrypt = false
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.BundledAssemblies.Select(Path.GetFileName), Is.EqualTo(new[] { "Builder.dll" }));
            Assert.That(File.Exists(nativePath), Is.True);
        }
    }
}
