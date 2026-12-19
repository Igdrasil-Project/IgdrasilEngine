using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture, NonParallelizable, Category("RuneGpu")]
public sealed class ForgeDirectionalVolumeCacheTests
{
    [Test, Apartment(ApartmentState.STA)]
    public void RotationReusesTheCaptureAndFilteringCrossesAllCubeEdges()
    {
        if (!NativeLibrary.TryLoad("Bifrost", out var library))
        {
            Assert.Ignore("Native Bifrost unavailable.");
            return;
        }
        NativeLibrary.Free(library);
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");

        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            using var context = ForgeContext.CreateVulkan(validation: true);
            using var window = context.OpenWindow(new() { Width = 64, Height = 64, Title = "Directional volume cache" });
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang!);
            using var pass = new ForgeVolumePass(context, compiler);
            const uint resolution = 35;
            using var cache = pass.CreateDirectionalCache(compiler, resolution, tileSize: 8);
            using var integrator = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Integration), compiler);
            using var scene = context.CreateRenderTarget(new(3, 3) { ColorFormat = ForgeRenderTargetColorFormat.Rgba16Float });
            using var output = context.CreateRenderTarget(new(3, 3));
            using var wideScene = context.CreateRenderTarget(new(41, 25) { ColorFormat = ForgeRenderTargetColorFormat.Rgba16Float });
            using var wideOutput = context.CreateRenderTarget(new(41, 25));

            using var fallbackRadiance = context.CreateTexture(3, 3,
                Enumerable.Repeat(new byte[] { 200, 30, 20, 255 }, 9).SelectMany(pixel => pixel).ToArray(), false);
            using var fallbackTransmission = context.CreateTexture(3, 3, new byte[3 * 3 * 4], false);
            ForgeVolume[] volumes = [new(1, FMatrix4x4.Identity, new(default, 1), new(1, 0))];
            var settings = new ForgeView { NearPlane = .001f, FarPlane = 8, ClearColor = new(.10f, .16f, .22f, 1) };

            Assert.That(window.Update(), Is.True);
            using (var cancelled = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame."))
            {
                Assert.That(cache.Record(cancelled, default, 1, integrator, volumes, settings), Is.True);
                cancelled.Cancel();
            }

            byte[] Render(FVector3 direction, bool? rebuild = null, ulong revision = 1, float depth = 1, bool fallback = false, bool resize = false)
            {
                Assert.That(window.Update(), Is.True);
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame.");
                var back = -direction.Normalized;
                var axis = MathF.Abs(back.Y) < .99f ? new FVector3(0, 1, 0) : new FVector3(0, 0, 1);
                var right = FVector3.Cross(axis, back).Normalized;
                var up = FVector3.Cross(back, right);
                var view = settings with
                {
                    VerticalFieldOfView = resize ? 1.1f : settings.VerticalFieldOfView,
                    View = new FMatrix4x4(right.X, right.Y, right.Z, 0, up.X, up.Y, up.Z, 0,
                        back.X, back.Y, back.Z, 0, 0, 0, 0, 1)
                };
                var opaque = resize ? wideScene : scene;
                var target = resize ? wideOutput : output;
                var viewport = (target.Options.Width, target.Options.Height);
                var updated = cache.Record(frame, default, revision, integrator, volumes, view, viewport);
                if (rebuild.HasValue) Assert.That(updated, Is.EqualTo(rebuild.Value), $"Direction {direction}");
                Assert.That(cache.LastIntegratedRayCount == 0, Is.EqualTo(!updated));
                Assert.That(cache.LastUpdatedTileCount, Is.LessThanOrEqualTo(cache.LastVisibleTileCount));
                Assert.That(cache.LastIntegratedRayCount, Is.LessThan(6ul * resolution * resolution));
                frame.SetView(view);
                frame.BeginPass(opaque, new() { ClearDepth = depth });
                frame.EndPass();
                cache.RecordComposite(frame, opaque, view, output: target,
                    fallbackRadiance: fallback ? fallbackRadiance : null,
                    fallbackTransmittance: fallback ? fallbackTransmission : null);
                frame.Present();
                var center = (int)(target.Options.Width * target.Options.Height / 2 * 4);
                var samples = target.ReadColorRgba8();
                if (resize)
                {
                    var projection = view.GetProjection(viewport.Item1, viewport.Item2);
                    for (int y = 0; y < viewport.Item2; y++)
                        for (int x = 0; x < viewport.Item1; x++)
                        {
                            float u = (2 * x + 1f) / viewport.Item1 - 1;
                            float v = (2 * y + 1f) / viewport.Item2 - 1;
                            var ray = right * (u / projection.M00) + up * (v / projection.M11) - back;
                            int pixel = (int)((y * viewport.Item1 + x) * 4);
                            CheckDirection(samples[pixel..(pixel + 3)], ray);
                        }
                }
                return samples[center..(center + 3)];
            }

            static void CheckDirection(byte[] pixel, FVector3 direction)
            {
                var d = direction.Normalized;
                float[] emissivity = [.32f + .18f*d.X, .32f + .18f*d.Y, .32f + .18f*d.Z];
                float[] extinction = [.55f, .65f, .75f];
                float[] background = [.10f, .16f, .22f];
                for (int c = 0; c < 3; c++)
                {
                    var t = MathF.Exp(-extinction[c] * .999f);
                    var expected = (emissivity[c] * (1 - t) + background[c] * t) * 255;
                    Assert.That(pixel[c], Is.EqualTo(expected).Within(1.4), $"Direction {d}, RGB {c}");
                }
            }

            var first = new FVector3(0, 0, -1);
            var expectedReturn = Render(first, rebuild: true);
            CheckDirection(expectedReturn, first);
            var firstRays = cache.LastIntegratedRayCount;
            var opposite = new FVector3(0, 0, 1);
            var otherSide = Render(opposite, rebuild: true);
            CheckDirection(otherSide, opposite);
            var oppositeRays = cache.LastIntegratedRayCount;
            Assert.That(Render(first, rebuild: false), Is.EqualTo(expectedReturn));
            Assert.That(Render(opposite, rebuild: false), Is.EqualTo(otherSide));
            int maximumSeam = 0;
            const float epsilon = .0002f;
            void Edge(FVector3 a, FVector3 b)
            {
                var left = Render(a);
                var right = Render(b);
                CheckDirection(left, a);
                CheckDirection(right, b);
                for (int c = 0; c < 3; c++)
                    maximumSeam = Math.Max(maximumSeam, Math.Abs(left[c] - right[c]));
            }

            foreach (int i in new[] { -1, 1 })
                foreach (int j in new[] { -1, 1 })
                {
                    Edge(new(i * (1 + epsilon), j, .23f), new(i, j * (1 + epsilon), .23f));
                    Edge(new(i * (1 + epsilon), .23f, j), new(i, .23f, j * (1 + epsilon)));
                    Edge(new(.23f, i * (1 + epsilon), j), new(.23f, i, j * (1 + epsilon)));
                    foreach (int k in new[] { -1, 1 })
                        Edge(new(i * (1 + epsilon), j, k), new(i, j, k * (1 + epsilon)));
                }

            Assert.That(maximumSeam, Is.LessThanOrEqualTo(1));
            Assert.That(Render(first), Is.EqualTo(expectedReturn));
            Assert.That(Render(first, resize: true), Is.EqualTo(expectedReturn));
            Assert.That(Render(first, rebuild: false, resize: true), Is.EqualTo(expectedReturn));
            Render(new(1, 1, 1), rebuild: true, revision: 3, resize: true);
            Render(new(-1, -1, 1), rebuild: true, revision: 4, resize: true);
            Render(new(1, -1, -1), rebuild: true, revision: 5, resize: true);
            Render(new(-1, 1, -1), rebuild: true, revision: 6, resize: true);
            var projection = settings.GetProjection(3, 3);
            float opaqueInMedium = -projection.M22 + projection.M23 / .25f;
            Assert.That(Render(first, depth: opaqueInMedium, fallback: true), Is.EqualTo(new byte[] { 200, 30, 20 }));
            Assert.That(Render(first, rebuild: true, revision: 2), Is.EqualTo(expectedReturn));
            Assert.That(errors, Is.Empty);
            TestContext.WriteLine($"Cold view: {firstRays}, opposite view: {oppositeRays}, full cube: {6 * resolution * resolution} rays.");
            TestContext.WriteLine($"Worst discontinuity across 20 edge and corner pairs: {maximumSeam}/255.");
            TestContext.WriteLine("Validated every pixel of five 41x25 views against the analytic integrator.");
        }
        finally { ForgeLogging.SetCallback(null); }
    }

    [TestCase(2u, false)]
    [TestCase(2u, true)]
    [TestCase(4u, false)]
    [TestCase(4u, true)]
    [Apartment(ApartmentState.STA)]
    public void CheckerboardAccumulatesExactCoverageAndReconstructsEveryFrame(uint stride, bool synchronized)
    {
        if (!NativeLibrary.TryLoad("Bifrost", out var library))
        {
            Assert.Ignore("Native Bifrost unavailable.");
            return;
        }
        NativeLibrary.Free(library);
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");

        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            using var context = ForgeContext.CreateVulkan(validation: true);
            using var window = context.OpenWindow(new() { Width = 64, Height = 64, Title = "Directional checkerboard" });
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang!);
            using var pass = new ForgeVolumePass(context, compiler);
            const uint resolution = 128, imageSize = 33;
            using var denseCache = pass.CreateDirectionalCache(compiler, resolution);
            using var cache = pass.CreateDirectionalCache(compiler, resolution, checkerboardSize: stride);
            cache.SynchronizeCheckerboard = synchronized;
            using var integrator = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Integration), compiler);
            using var coverage = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Coverage), compiler);
            using var scene = context.CreateRenderTarget(new(imageSize, imageSize)
                { ColorFormat = ForgeRenderTargetColorFormat.Rgba16Float });
            using var output = context.CreateRenderTarget(new(imageSize, imageSize));
            ForgeVolume[] volumes = [new(1, FMatrix4x4.Identity, new(default, 1), new(1, 0))];
            var settings = new ForgeView
                { NearPlane = .001f, FarPlane = 8, VerticalFieldOfView = .6f, ClearColor = new(.10f, .16f, .22f, 1) };

            (byte[] Pixels, uint[] Samples, ulong Rays) Render(ForgeDirectionalVolumeCache active, ForgeView view)
            {
                Assert.That(window.Update(), Is.True);
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame.");
                active.Record(frame, default, 0, integrator, volumes, view, (imageSize, imageSize));
                frame.SetView(view);
                frame.BeginPass(scene);
                frame.EndPass();
                active.RecordComposite(frame, scene, view, output: output);

                using var bounds = active.GetBoundsTexture();
                coverage.Parameters.SetTexture("Bounds", bounds);
                coverage.Execute(frame, resolution * 3, resolution * 2);
                frame.Present();
                return (output.ReadColorRgba8(), coverage.ReadColorUint32("Coverage"), active.LastIntegratedRayCount);
            }

            var dense = Render(denseCache, settings);
            Assert.That(dense.Rays, Is.EqualTo(4096));
            Assert.That(dense.Samples.Count(value => value != 0), Is.EqualTo(dense.Rays));

            var oldMask = new uint[dense.Samples.Length];
            ulong totalRays = 0;
            uint phases = stride * stride;
            for (uint phase = 0; phase < phases; phase++)
            {
                var sparse = Render(cache, settings);
                Assert.That(sparse.Rays, Is.EqualTo(dense.Rays / phases), $"phase {phase}");
                totalRays += sparse.Rays;
                int newSamples = 0;
                for (int i = 0; i < sparse.Samples.Length; i++)
                {
                    uint current = sparse.Samples[i];
                    if (current == oldMask[i]) continue;
                    Assert.That(current, Is.EqualTo(1), $"lost sample {i}");
                    Assert.That(dense.Samples[i], Is.EqualTo(1), $"sample outside dense view {i}");
                    uint x = (uint)i % (3 * resolution) % resolution;
                    uint y = (uint)i / (3 * resolution) % resolution;
                    Assert.That((x % stride) + stride * (y % stride), Is.EqualTo(phase));
                    newSamples++;
                }
                Assert.That(newSamples, Is.EqualTo(sparse.Rays));
                for (int i = 0; i < sparse.Pixels.Length; i++)
                    Assert.That(sparse.Pixels[i], Is.EqualTo(dense.Pixels[i]).Within(1), $"phase {phase}, component {i}");
                oldMask = sparse.Samples;
            }

            Assert.That(totalRays, Is.EqualTo(dense.Rays));
            Assert.That(oldMask, Is.EqualTo(dense.Samples));
            Assert.That(Render(cache, settings).Rays, Is.Zero);

            if (synchronized && stride == 4)
            {
                using var bounded = pass.CreateDirectionalCache(compiler, resolution, checkerboardSize: stride);
                bounded.SynchronizeCheckerboard = true;
                bounded.MaxTilesPerFrame = 4;
                bounded.MaxCaptureRegionsPerFrame = 1;
                var previousMask = new uint[dense.Samples.Length];
                uint previousPhase = 0;
                ulong boundedRays = 0;
                for (uint update = 0; update <= phases * 16; update++)
                {
                    var current = Render(bounded, settings);
                    Assert.That(bounded.LastCaptureRegionCount, Is.LessThanOrEqualTo(1));
                    Assert.That(current.Rays, Is.LessThanOrEqualTo(64));
                    if (current.Rays == 0) break;
                    boundedRays += current.Rays;
                    uint? pattern = null;
                    for (int i = 0; i < current.Samples.Length; i++)
                    {
                        if (current.Samples[i] == previousMask[i]) continue;
                        uint x = (uint)i % (3 * resolution) % resolution;
                        uint y = (uint)i / (3 * resolution) % resolution;
                        uint samplePhase = x % stride + stride * (y % stride);
                        pattern ??= samplePhase;
                        Assert.That(samplePhase, Is.EqualTo(pattern.Value), "Every update in a frame must use the same pattern.");
                    }
                    Assert.That(pattern, Is.Not.Null);
                    Assert.That(pattern!.Value, Is.InRange(previousPhase, previousPhase + 1), "Finish the current visible pattern before advancing.");
                    previousPhase = pattern.Value;
                    previousMask = current.Samples;
                    Assert.That(update, Is.LessThan(phases * 16), "Budgeted phases must finish the cycle.");
                }
                Assert.That(previousMask, Is.EqualTo(dense.Samples));
                Assert.That(boundedRays, Is.EqualTo(dense.Rays));
            }

            // Turn toward a previously unseen corner. Verify the whole viewport on the first
            // sparse frame, including rays reconstructed from taps on the adjacent faces.
            var back = new FVector3(-1, -1, 1).Normalized;
            var right = FVector3.Cross(new FVector3(0, 1, 0), back).Normalized;
            var up = FVector3.Cross(back, right);
            var corner = settings with
            {
                View = new FMatrix4x4(right.X, right.Y, right.Z, 0, up.X, up.Y, up.Z, 0, back.X, back.Y, back.Z, 0, 0, 0, 0, 1)
            };
            var sparseCorner = Render(cache, corner);
            var denseCorner = Render(denseCache, corner);
            Assert.That(sparseCorner.Rays, Is.GreaterThan(0));
            for (int i = 0; i < sparseCorner.Pixels.Length; i++)
                Assert.That(sparseCorner.Pixels[i], Is.EqualTo(denseCorner.Pixels[i]).Within(2), $"cube corner, component {i}");
            Assert.That(Render(cache, settings).Rays, Is.Zero);
            Assert.That(errors, Is.Empty);

            TestContext.WriteLine($"{stride}x{stride}: {dense.Rays / phases} rays per frame, {totalRays} over {phases} frames, {dense.Rays} dense.");

            if (stride == 4)
            {
                const uint oddResolution = 19;
                using var oddCache = pass.CreateDirectionalCache(compiler, oddResolution, tileSize: 8, checkerboardSize: stride);
                FVector3[] axes = [new(1,0,0), new(-1,0,0), new(0,1,0), new(0,-1,0), new(0,0,1), new(0,0,-1)];
                ulong cubeRays = 0;
                for (uint phase = 0; phase < phases; phase++)
                {
                    Assert.That(window.Update(), Is.True);
                    using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame.");
                    foreach (var forward in axes)
                    {
                        var z = -forward;
                        var axis = MathF.Abs(z.Y) == 1 ? new FVector3(0, 0, 1) : new FVector3(0, 1, 0);
                        var x = FVector3.Cross(axis, z);
                        var y = FVector3.Cross(z, x);
                        var view = settings with
                        {
                            VerticalFieldOfView = 1.8f,
                            View = new FMatrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)
                        };
                        oddCache.Record(frame, default, 0, integrator, volumes, view, (imageSize, imageSize));
                        cubeRays += oddCache.LastIntegratedRayCount;
                    }
                    using var bounds = oddCache.GetBoundsTexture();
                    coverage.Parameters.SetTexture("Bounds", bounds);
                    coverage.Execute(frame, oddResolution * 3, oddResolution * 2);
                    frame.Present();
                    var samples = coverage.ReadColorUint32("Coverage");
                    for (int i = 0; i < samples.Length; i++)
                    {
                        uint x = (uint)i % (3 * oddResolution) % oddResolution;
                        uint y = (uint)i / (3 * oddResolution) % oddResolution;
                        uint expected = (x % stride) + stride * (y % stride) <= phase ? 1u : 0u;
                        Assert.That(samples[i], Is.EqualTo(expected), $"partial edge, phase {phase}, texel {i}");
                    }
                }
                Assert.That(cubeRays, Is.EqualTo(6ul * oddResolution * oddResolution));
                TestContext.WriteLine($"Odd cube with partial tiles: all {cubeRays} texels integrated exactly once.");
            }

        }
        finally { ForgeLogging.SetCallback(null); }
    }

    [Test, Apartment(ApartmentState.STA)]
    public void ExpirationPrioritizesEmptyTilesAndRejectsPriorGenerations()
    {
        if (!NativeLibrary.TryLoad("Bifrost", out var library))
        {
            Assert.Ignore("Native Bifrost unavailable.");
            return;
        }
        NativeLibrary.Free(library);
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");

        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            using var context = ForgeContext.CreateVulkan(validation: true);
            using var window = context.OpenWindow(new() { Width = 64, Height = 64, Title = "Directional expiration" });
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang!);
            using var pass = new ForgeVolumePass(context, compiler);
            const uint resolution = 64, imageSize = 9;
            const int tileSize = 16;
            var clock = new CacheClock();
            using var cache = pass.CreateDirectionalCache(compiler, clock, resolution, tileSize: tileSize);
            using var integrator = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Integration), compiler);
            using var metadata = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Metadata), compiler);
            using var scene = context.CreateRenderTarget(new(imageSize, imageSize)
                { ColorFormat = ForgeRenderTargetColorFormat.Rgba16Float });
            using var output = context.CreateRenderTarget(new(imageSize, imageSize));
            ForgeVolume[] volumes = [new(1, FMatrix4x4.Identity, new(default, 1), new(1, 0))];
            var narrow = new ForgeView
                { NearPlane = .001f, FarPlane = 8, VerticalFieldOfView = .15f, ClearColor = new(.10f, .16f, .22f, 1) };
            var wide = narrow with { VerticalFieldOfView = 1.15f };
            var opposite = narrow with { View = new FMatrix4x4(-1, 0, 0, 0, 0, 1, 0, 0, 0, 0, -1, 0, 0, 0, 0, 1) };

            (byte[] Pixels, uint[] Samples) Render(ForgeView view, ulong revision = 0, ForgeView? compositeView = null)
            {
                Assert.That(window.Update(), Is.True);
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame.");
                cache.Record(frame, default, revision, integrator, volumes, view, (imageSize, imageSize));
                var display = compositeView ?? view;
                frame.SetView(display);
                frame.BeginPass(scene);
                frame.EndPass();
                cache.RecordComposite(frame, scene, display, output: output);

                using var bounds = cache.GetBoundsTexture();
                metadata.Parameters.SetTexture("Bounds", bounds);
                metadata.Execute(frame, resolution * 3, resolution * 2);
                frame.Present();
                return (output.ReadColorRgba8(), metadata.ReadColorUint32("Data"));
            }

            var initial = Render(narrow);
            var priorGeneration = Render(opposite);
            cache.SoftExpirationSeconds = 1;
            cache.HardExpirationSeconds = 3;
            cache.MaxTilesPerFrame = 0;
            clock.Seconds = 4;
            Assert.That(Render(narrow).Pixels, Is.EqualTo(initial.Pixels));
            cache.ExpirationPolicy = ForgeVolumeCacheExpirationPolicy.SoftExpiration;
            Assert.That(Render(narrow).Pixels, Is.EqualTo(initial.Pixels));
            cache.ExpirationPolicy = ForgeVolumeCacheExpirationPolicy.HardExpiration;
            var opaque = Render(narrow).Pixels;
            Assert.That(opaque, Is.Not.EqualTo(initial.Pixels));
            for (int i = 0; i < opaque.Length; i += 4)
            {
                Assert.That(opaque[i], Is.EqualTo(26).Within(1));
                Assert.That(opaque[i + 1], Is.EqualTo(41).Within(1));
                Assert.That(opaque[i + 2], Is.EqualTo(56).Within(1));
            }
            cache.ExpirationPolicy = ForgeVolumeCacheExpirationPolicy.AdaptiveExpiration;
            Assert.That(Render(narrow).Pixels, Is.EqualTo(opaque));

            cache.MaxTilesPerFrame = 1;
            var previous = Render(wide).Samples;
            Assert.That(cache.LastMissingTileUpdates, Is.EqualTo(1));
            Assert.That(cache.LastStaleTileUpdates, Is.Zero);
            Assert.That(Changed(previous, priorGeneration.Samples, oldStatus: 0, newStatus: 1), Is.EqualTo(tileSize * tileSize));

            bool refreshed = false;
            for (int i = 0; i < 96; i++)
            {
                var current = Render(wide).Samples;
                Assert.That(cache.LastIntegratedRayCount, Is.EqualTo(tileSize * tileSize));
                if (cache.LastStaleTileUpdates == 1)
                {
                    Assert.That(cache.LastMissingTileUpdates, Is.Zero);
                    Assert.That(Changed(current, previous, oldStatus: 1, newStatus: 1), Is.EqualTo(tileSize * tileSize));
                    previous = current;
                    refreshed = true;
                    break;
                }
                Assert.That(cache.LastMissingTileUpdates, Is.EqualTo(1));
                previous = current;
            }
            Assert.That(refreshed, Is.True);

            clock.Seconds = 6;
            Assert.That(window.Update(), Is.True);
            using (var cancelled = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame."))
            {
                Assert.That(cache.Record(cancelled, default, 0, integrator, volumes, wide, (imageSize, imageSize)), Is.True);
                Assert.That(cache.LastStaleTileUpdates, Is.EqualTo(1));
                cancelled.Cancel();
            }
            var oldest = Render(wide).Samples;
            Assert.That(cache.LastStaleTileUpdates, Is.EqualTo(1));
            Assert.That(Changed(oldest, previous, oldStatus: 1, newStatus: 1, newTime: 6), Is.EqualTo(tileSize * tileSize));

            cache.ExpirationPolicy = ForgeVolumeCacheExpirationPolicy.KeepUntilUpdated;
            var invalidated = Render(wide, revision: 1, compositeView: opposite);
            Assert.That(cache.Generation, Is.EqualTo(1));
            Assert.That(cache.LastMissingTileUpdates, Is.EqualTo(1));
            Assert.That(invalidated.Pixels, Is.EqualTo(opaque));
            Assert.That(invalidated.Samples.Where((_, i) => i % 2 == 0).Count(status => status == 5),
                Is.EqualTo(tileSize * tileSize));
            Assert.That(invalidated.Samples.Where((_, i) => i % 2 == 0).Count(status => status == 1), Is.Positive);

            cache.MaxTilesPerFrame = int.MaxValue;
            cache.MaxCaptureRegionsPerFrame = 1;
            var broad = wide with { VerticalFieldOfView = 1.8f };
            int captures = 0;
            for (int update = 0; update < 32; update++)
            {
                Render(broad, revision: 2);
                Assert.That(cache.LastCaptureRegionCount, Is.LessThanOrEqualTo(1));
                captures += cache.LastCaptureRegionCount;
                if (cache.LastIntegratedRayCount == 0) break;
                Assert.That(update, Is.LessThan(31), "Deferred regions must eventually fill.");
            }
            Assert.That(captures, Is.GreaterThan(1), "The view must need multiple rectangular captures.");
            cache.MaxCaptureRegionsPerFrame = 0;
            Render(opposite, revision: 2);
            Assert.That(cache.LastCaptureRegionCount, Is.Zero);
            Assert.That(cache.LastIntegratedRayCount, Is.Zero);
            cache.MaxCaptureRegionsPerFrame = 1;
            Render(opposite, revision: 2);
            Assert.That(cache.LastCaptureRegionCount, Is.EqualTo(1));

            Assert.That(window.Update(), Is.True);
            using (var limited = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame."))
            {
                Assert.That(cache.Record(limited, default, 3, integrator, volumes, broad, (imageSize, imageSize)), Is.True);
                Assert.That(cache.LastCaptureRegionCount, Is.EqualTo(1));
                Assert.That(cache.Record(limited, default, 3, integrator, volumes, opposite, (imageSize, imageSize)), Is.False);
                Assert.That(cache.LastCaptureRegionCount, Is.Zero, "The region budget spans all Record calls in one frame.");
                limited.Cancel();
            }
            Render(broad, revision: 3);
            Assert.That(cache.LastCaptureRegionCount, Is.EqualTo(1), "Cancelled captures must be retried.");
            Assert.That(errors.ToArray(), Is.Empty, string.Join("\n", errors));

            static int Changed(uint[] current, uint[] previous, uint oldStatus, uint newStatus, float newTime = 4)
            {
                int count = 0;
                for (int i = 0; i < current.Length; i += 2)
                    if (previous[i] == oldStatus && current[i] == newStatus &&
                        BitConverter.UInt32BitsToSingle(previous[i + 1]) == 0 &&
                        BitConverter.UInt32BitsToSingle(current[i + 1]) == newTime)
                        count++;
                return count;
            }
        }
        finally { ForgeLogging.SetCallback(null); }
    }

    [TestCase(1u), TestCase(4u), Apartment(ApartmentState.STA)]
    public void TemporalHistorySurvivesRevisionsMotionAndAgeAndReplacesPreviousCycle(uint stride)
    {
        if (!NativeLibrary.TryLoad("Bifrost", out var library))
        {
            Assert.Ignore("Native Bifrost unavailable.");
            return;
        }
        NativeLibrary.Free(library);
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            using var context = ForgeContext.CreateVulkan(validation: true);
            using var window = context.OpenWindow(new() { Width = 64, Height = 64, Title = "Persistent optical history" });
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang!);
            using var pass = new ForgeVolumePass(context, compiler);
            var clock = new CacheClock();
            const uint resolution = 32, imageSize = 9;
            using var cache = pass.CreateDirectionalCache(compiler, clock, resolution, tileSize: 8, checkerboardSize: stride);
            cache.TemporalHistoryEnabled = true;
            cache.TemporalWindowSeconds = 10;
            cache.SynchronizeCheckerboard = true;
            cache.ExpirationPolicy = ForgeVolumeCacheExpirationPolicy.SoftExpiration;
            cache.SoftExpirationSeconds = .25f;
            cache.HardExpirationSeconds = 2;
            using var reference = pass.CreateDirectionalCache(compiler, resolution, tileSize: 8);
            using var integrator = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Integration), compiler);
            using var metadata = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Metadata), compiler);
            using var scene = context.CreateRenderTarget(new(imageSize, imageSize)
                { ColorFormat = ForgeRenderTargetColorFormat.Rgba16Float });
            using var output = context.CreateRenderTarget(new(imageSize, imageSize));
            ForgeVolume[] volumes = [new(1, FMatrix4x4.Identity, new(default, 1), new(1, 0))];
            var settings = new ForgeView { NearPlane = .001f, FarPlane = 8, VerticalFieldOfView = .6f,
                ClearColor = new(.10f, .16f, .22f, 1) };

            (byte[] Pixels, uint[] Samples) Render(ForgeDirectionalVolumeCache active, ulong revision, FVector3 origin = default)
            {
                Assert.That(window.Update(), Is.True);
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame.");
                var camera = settings with { View = FMatrix4x4.TranslationMatrix(-origin) };
                active.Record(frame, origin, revision, integrator, volumes, camera, (imageSize, imageSize));
                frame.SetView(camera);
                frame.BeginPass(scene);
                frame.EndPass();
                active.RecordComposite(frame, scene, camera, output: output);
                using var bounds = active.GetBoundsTexture();
                metadata.Parameters.SetTexture("Bounds", bounds);
                metadata.Execute(frame, resolution * 3, resolution * 2);
                frame.Present();
                return (output.ReadColorRgba8(), metadata.ReadColorUint32("Data"));
            }

            var initial = Render(cache, 0);
            for (uint phase = 1; phase < stride * stride; phase++) initial = Render(cache, 0);
            cache.MaxTilesPerFrame = 0;
            integrator.Parameters.SetFloat("Gain", 3);
            clock.Seconds = 1;
            var frozen = Render(cache, 1);
            Assert.That(cache.Generation, Is.EqualTo(1));
            Assert.That(cache.LastIntegratedRayCount, Is.Zero);
            Assert.That(frozen.Samples, Is.EqualTo(initial.Samples), "A logical refresh must retain the old atlas until its samples are replaced.");
            Assert.That(frozen.Pixels, Is.EqualTo(initial.Pixels), "Previously accumulated optical data must remain visible.");

            cache.MaxTilesPerFrame = int.MaxValue;
            var blended = Render(cache, 1);
            for (uint phase = 1; phase < stride * stride; phase++) blended = Render(cache, 1);
            Assert.That(blended.Pixels, Is.EqualTo(initial.Pixels), "A newly written checkerboard sample must start from the displayed history.");
            var fresh = Render(reference, 0);
            cache.MaxTilesPerFrame = 0;
            clock.Seconds = 12;
            blended = Render(cache, 1);
            int center = (int)(imageSize * imageSize / 2 * 4);
            for (int channel = 0; channel < 3; channel++)
                Assert.That(blended.Pixels[center + channel],
                    Is.EqualTo(fresh.Pixels[center + channel]).Within(2),
                    "A complete checkerboard revisit must replace the previous cycle instead of averaging it into later cycles.");
            Assert.That(blended.Samples.Where((_, index) => index % 2 == 1)
                .Count(time => BitConverter.UInt32BitsToSingle(time) == 1), Is.Positive);

            clock.Seconds = 13;
            cache.MaxTilesPerFrame = 0;
            var shifted = Render(cache, 1, new(.01f, 0, 0));
            Assert.That(cache.Generation, Is.EqualTo(1), "Rolling the ray origin must retain the optical generation.");
            Assert.That(shifted.Samples, Is.EqualTo(blended.Samples));
            for (int channel = 0; channel < 3; channel++)
                Assert.That(shifted.Pixels[center + channel], Is.EqualTo(blended.Pixels[center + channel]).Within(4));

            cache.MaxTilesPerFrame = 1;
            Render(cache, 1, new(.01f, 0, 0));
            Assert.That(cache.LastStaleTileUpdates, Is.EqualTo(1));
            Assert.That(window.Update(), Is.True);
            using (var cancelled = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame."))
            {
                var origin = new FVector3(.02f, 0, 0);
                Assert.That(cache.Record(cancelled, origin, 1, integrator, volumes,
                    settings with { View = FMatrix4x4.TranslationMatrix(-origin) }, (imageSize, imageSize)), Is.True);
                cancelled.Cancel();
            }
            var persisted = Render(cache, 1, new(.02f, 0, 0));
            Assert.That(cache.LastStaleTileUpdates, Is.EqualTo(1), "Cancelled motion refreshes must stay pending.");
            cache.MaxTilesPerFrame = 0;
            clock.Seconds = 24;
            persisted = Render(cache, 1, new(.02f, 0, 0));
            clock.Seconds = 100;
            var dormant = Render(cache, 1, new(.02f, 0, 0));
            Assert.That(dormant.Samples, Is.EqualTo(persisted.Samples));
            Assert.That(dormant.Pixels, Is.EqualTo(persisted.Pixels), "Soft aging must retain the displayed history.");
            // A previously visible direction must not keep the old sphere while a cold
            // direction at the same camera origin immediately shows the current medium.
            cache.MaxTilesPerFrame = int.MaxValue;
            var movedOrigin = new FVector3(.08f, 0, 0);
            integrator.Parameters.SetFloat("Gain", 5);
            var coldMotion = Render(reference, 0, movedOrigin);
            var moved = Render(cache, 1, movedOrigin);
            var motionError = moved.Pixels.Select((value, index) => index % 4 == 3 ? 0 :
                Math.Abs(value - coldMotion.Pixels[index])).Max();
            Assert.That(motionError, Is.LessThanOrEqualTo(4),
                "A fresh checkerboard phase must reconstruct outdated neighbors instead of leaving alternating old/new texels.");
            // Old timestamps can differ per tile after budgeted and cancelled updates;
            // wait for the actual visible sweep, not an assumed N*N frame count.
            for (uint update = 0; update < stride * stride * stride * stride; update++)
            {
                moved = Render(cache, 1, movedOrigin);
                if (cache.LastUpdatedTileCount == 0) break;
            }
            Assert.That(cache.LastUpdatedTileCount, Is.Zero, "The visible checkerboard sweep must finish.");
            var cold = Render(reference, 0, movedOrigin);
            for (int channel = 0; channel < 3; channel++)
                Assert.That(moved.Pixels[center + channel], Is.EqualTo(cold.Pixels[center + channel]).Within(2),
                    "History displaced by multiple texels must converge as quickly as a newly visible direction.");
            volumes[0].Transform = FMatrix4x4.TranslationMatrix(new(0, 0, -5));
            Render(cache, 2);
            for (uint phase = 1; phase < stride * stride; phase++) Render(cache, 2);
            cache.MaxTilesPerFrame = 0;
            var previousMotion = Render(cache, 2).Pixels;
            var previousReference = Render(reference, 2).Pixels;
            var largestJump = 0;
            var largestReferenceJump = 0;
            for (var step = 1; step <= 32; step++)
            {
                var currentMotion = Render(cache, 2, new(step * .01f, 0, 0)).Pixels;
                Assert.That(cache.LastIntegratedRayCount, Is.Zero, "Reprojection must not integrate missing history.");
                for (var i = 0; i < currentMotion.Length; i++)
                    if (i % 4 != 3) largestJump = Math.Max(largestJump, Math.Abs(currentMotion[i] - previousMotion[i]));
                var currentReference = Render(reference, 2, new(step * .01f, 0, 0)).Pixels;
                for (var i = 0; i < currentReference.Length; i++)
                    if (i % 4 != 3) largestReferenceJump = Math.Max(largestReferenceJump, Math.Abs(currentReference[i] - previousReference[i]));
                previousReference = currentReference;
                previousMotion = currentMotion;
            }
            Assert.That(largestJump, Is.LessThanOrEqualTo(largestReferenceJump + 2),
                "A slowly moving silhouette must interpolate cached samples instead of jumping between checkerboard phases.");
            Assert.That(errors.ToArray(), Is.Empty, string.Join("\n", errors));
        }
        finally { ForgeLogging.SetCallback(null); }
    }


    [TestCase(2u), TestCase(4u), Apartment(ApartmentState.STA)]
    public void MotionPreviewCoversTheFrustumWithoutClearingFineHistoryOrExceedingRayBudget(uint stride)
    {
        if (!NativeLibrary.TryLoad("Bifrost", out var library)) { Assert.Ignore("Native Bifrost unavailable."); return; }
        NativeLibrary.Free(library);
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            using var context = ForgeContext.CreateVulkan(validation: true);
            using var window = context.OpenWindow(new() { Width = 64, Height = 64, Title = "Budgeted motion preview" });
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang!);
            using var pass = new ForgeVolumePass(context, compiler);
            var clock = new CacheClock();
            using var cache = pass.CreateDirectionalCache(compiler, clock, 128, tileSize: 16, checkerboardSize: stride);
            cache.TemporalHistoryEnabled = cache.MotionPreviewEnabled = true;
            cache.SynchronizeCheckerboard = true;
            cache.MaxTilesPerFrame = 1;
            cache.MaxCaptureRegionsPerFrame = 6;
            using var integrator = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Integration), compiler);
            integrator.Parameters.SetFloat("Gain", 0);
            using var metadata = context.CreateRenderPipeline(RuneShaderDefinition.Parse(Metadata), compiler);
            using var scene = context.CreateRenderTarget(new(9, 9) { ColorFormat = ForgeRenderTargetColorFormat.Rgba16Float });
            using var output = context.CreateRenderTarget(new(9, 9));
            ForgeVolume[] volumes = [new(1, FMatrix4x4.Identity, new(default, 1), new(1, 0))];
            var view = new ForgeView { NearPlane = .001f, FarPlane = 8, VerticalFieldOfView = .6f, ClearColor = new(.5f, .5f, .5f, 1) };
            var budget = (16 / stride) * (16 / stride);
            uint[] Render(FVector3 origin, bool turned = false)
            {
                Assert.That(window.Update(), Is.True);
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame.");
                var basis = turned ? new FMatrix4x4(-1,0,0,0, 0,1,0,0, 0,0,-1,0, 0,0,0,1) : FMatrix4x4.Identity;
                var camera = view with { View = basis * FMatrix4x4.TranslationMatrix(-origin) };
                cache.Record(frame, origin, 0, integrator, volumes, camera, (9u, 9u));
                Assert.That(cache.LastIntegratedRayCount, Is.LessThanOrEqualTo((ulong)budget));
                Assert.That(cache.LastUpdatedTileCount, Is.LessThanOrEqualTo(1));
                Assert.That(cache.LastCaptureRegionCount, Is.LessThanOrEqualTo(6));
                frame.SetView(camera); frame.BeginPass(scene); frame.EndPass();
                cache.RecordComposite(frame, scene, camera, output: output);
                using var bounds = cache.GetBoundsTexture();
                metadata.Parameters.SetTexture("Bounds", bounds);
                metadata.Execute(frame, 128 * 3, 128 * 2);
                frame.Present();
                var pixels = output.ReadColorRgba8();
                Assert.That(pixels.Where((_, i) => i % 4 != 3).Max(), Is.LessThan(110),
                    "Every pixel must use the absorbing cached medium, including a cold view, with no scene-colored holes.");
                return metadata.ReadColorUint32("Data");
            }
            Render(default);
            Assert.That(cache.LastIntegratedRayCount, Is.Positive);
            Render(default); Render(default);
            var fine = Render(default);
            clock.Seconds = 1;
            var moved = Render(new(.1f, 0, 0));
            Assert.That(cache.LastIntegratedRayCount, Is.Positive);
            for (var i = 0; i < fine.Length; i += 2)
                if (fine[i] != 0) Assert.That(moved[i], Is.Not.Zero, "A motion update must retain already stored fine texels.");
            Render(new(.1f, 0, 0), turned: true);
            Assert.That(window.Update(), Is.True);
            using (var cancelled = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame."))
            {
                cache.Record(cancelled, new(.2f, 0, 0), 0, integrator, volumes,
                    view with { View = FMatrix4x4.TranslationMatrix(new(-.2f, 0, 0)) }, (9u, 9u));
                cancelled.Cancel();
            }
            Render(new(.2f, 0, 0));
            Assert.That(cache.LastIntegratedRayCount, Is.Positive, "A cancelled preview must be retried.");
            Assert.That(window.Update(), Is.True);
            using (var repeated = window.BeginFrame() ?? throw new InvalidOperationException("No acquired test frame."))
            {
                var origin = new FVector3(.3f, 0, 0);
                var camera = view with { View = FMatrix4x4.TranslationMatrix(-origin) };
                cache.Record(repeated, origin, 0, integrator, volumes, camera, (9u, 9u));
                var firstRays = cache.LastIntegratedRayCount;
                var second = cache.Record(repeated, origin, 0, integrator, volumes, camera, (9u, 9u));
                Assert.That(second, Is.False, "A second recording must respect the preview's reserved tile budget.");
                Assert.That(firstRays + cache.LastIntegratedRayCount, Is.LessThanOrEqualTo((ulong)budget));
                repeated.Cancel();
            }
            Render(new(.3f, 0, 0));
            Assert.That(cache.LastIntegratedRayCount, Is.Positive, "A cancelled multi-recording frame must retry the preview.");            Assert.That(cache.Generation, Is.Zero, "Motion must not advance or clear the optical generation.");
        }
        finally { ForgeLogging.SetCallback(null); }
        Assert.That(errors.ToArray(), Is.Empty, string.Join("\n", errors));
    }
    private sealed class CacheClock : TimeProvider
    {
        public long Seconds { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Seconds * TimestampFrequency;
    }

    private const string Metadata = """"
        Shader "Tests/DirectionalMetadata"
        {
            Properties
            {
                Texture2D Bounds = ""
            }
            RenderTarget "Data"
            {
                ColorFormats Rg32Uint
                DepthFormat None
            }
            Pass "Copy"
            {
                Draw Fullscreen
                Target "Data"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    uint2 main(float4 position : SV_Position) : SV_Target {
                        float4 metadata = Bounds.Load(int3(position.xy, 0));
                        return uint2(uint(metadata.z), asuint(metadata.w));
                    }
                """
            }
        }
        """";


    private const string Coverage = """"
        Shader "Tests/CheckerboardCoverage"
        {
            Properties
            {
                Texture2D Bounds = ""
            }
            RenderTarget "Coverage"
            {
                ColorFormats R32Uint
                DepthFormat None
            }
            Pass "Copy"
            {
                Draw Fullscreen
                Target "Coverage"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    uint main(float4 position : SV_Position) : SV_Target {
                        return uint(Bounds.Load(int3(position.xy, 0)).z);
                    }
                """
            }
        }
        """";

    private const string Integration = """"
        Shader "Tests/DirectionalIntegration"
        {
            Properties
            {
                Float Gain = 1
                UInt VolumeDepthEncoding = 0
                UIntTexture2D VolumeIntervals0 = ""
                UIntTexture2D VolumeIntervals1 = ""
                UIntTexture2D VolumeIntervals2 = ""
                UIntTexture2D VolumeIntervals3 = ""
                UIntTexture2D VolumeIntervals4 = ""
                UIntTexture2D VolumeDescriptors = ""
            }
            RenderTarget "Scene"
            {
                External On
                ColorFormats Rgba16Float
                DepthFormat Depth32FloatStencil8
            }
            RenderTarget "Integrated"
            {
                ColorFormats Rgba16Float Rgba16Float
                ColorNames Radiance Transmittance
                DepthFormat None
            }
            Pass "Integrate"
            {
                Draw Fullscreen
                Target "Integrated"
                InputDepth "Scene"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    struct Output { float4 L : SV_Target0; float4 T : SV_Target1; };
                    Output main(float4 position : SV_Position)
                    {
                        uint2 pixel = uint2(position.xy);
                        float length = 0;
                        if (RuneGetVolumeIntervalCount(pixel) > 0) {
                            var span = RuneGetVolumeInterval(pixel, 0);
                            length = span.ExitDistance - span.EntryDistance;
                        }
                        float3 t = exp(-float3(.55, .65, .75) * length);
                        float3 source = (.32 + .18 * RuneGetVolumeRay(pixel).Direction) * Gain;
                        return Output(float4(source * (1 - t), 1), float4(t, 1));
                    }
                """
            }
        }
        """";
}
