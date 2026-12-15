using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.Mathematics.Matrices;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class ForgeVolumeBoundsIntegrationTests
{
    private const string Source = """"
        Shader "Tests/VolumeBounds"
        {
            Properties
            {
                Float OpaqueDepth = 0.9
            }
            RenderTarget "Scene"
            {
                External On
                ColorFormats Rgba8
                DepthFormat Depth32FloatStencil8
            }
            Pass "Opaque"
            {
                Draw Fullscreen
                DepthCompare Always
                DepthTest On
                DepthWrite On
                Fragment = """
                    float4 main(out float depth : SV_Depth) : SV_Target {
                        depth = OpaqueDepth; return float4(1, 0, 0, 1);
                    }
                """
            }
            Pass "InspectDepth"
            {
                Draw Fullscreen
                InputDepth "Scene"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    float4 main(float4 position : SV_Position) : SV_Target {
                        return float4(RuneDepth.Load(int3(uint2(position.xy), 0)).r, 0, 0, 1);
                    }
                """
            }
        }
        """";

    private const string ProbeSource = """"
        Shader "Tests/VolumeDescriptorProbe"
        {
            Properties
            {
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
                ColorFormats Rgba8
                DepthFormat Depth32FloatStencil8
            }
            Pass "InspectDescriptors"
            {
                Draw Fullscreen
                InputDepth "Scene"
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    float4 main(float4 position : SV_Position) : SV_Target {
                        uint2 pixel = uint2(position.xy);
                        uint count = RuneGetVolumeDescriptorCount();
                        return float4(count, RuneGetVolumeDescriptor(0).VolumeID,
                            RuneGetVolumeDescriptor(count).VolumeID, RuneGetVolumeIntervalCount(pixel)) / 255.0;
                    }
                """
            }
        }
        """";

    [TestCase(true, ForgeVolumeDepthEncoding.Perspective)]
    [TestCase(false, ForgeVolumeDepthEncoding.Perspective)]
    [TestCase(false, ForgeVolumeDepthEncoding.Reciprocal)]
    public void CameraInsideOverlappingBoundsClipsAtOpaqueDepthAndPreservesScene(bool legacy, ForgeVolumeDepthEncoding encoding)
    {
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            var definition = RuneShaderDefinition.Parse(Source);
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang);
            using var context = ForgeContext.CreateVulkan(true);
            using var window = context.OpenWindow(new() { Width = 32, Height = 32, Title = "Forge volume bounds" });
            using var mesh = context.CreateMesh([
                new ForgeVertex(new(-1,-1,0),new(0,0),new(0,0,1)),
                new ForgeVertex(new(3,-1,0),new(2,0),new(0,0,1)),
                new ForgeVertex(new(-1,3,0),new(0,2),new(0,0,1))], [0u,1u,2u]);
            const int size = 17;
            const int center = (size / 2 * size + size / 2) * 4;
            using var scene = context.CreateRenderTarget(new(size, size) { DepthFormat = ForgeRenderTargetDepthFormat.Depth32FloatStencil8 });
            using var inspectedDepth = context.CreateRenderTarget(new(size, size) { DepthFormat = ForgeRenderTargetDepthFormat.None });
            using var volumes = new ForgeVolumePass(context, compiler);
            using var opaque = context.CreateMaterial(compiler.Compile(definition, "Opaque"));
            using var inspect = context.CreateMaterial(compiler.Compile(definition, "InspectDepth"));
            var view = new ForgeView();
            var projection = view.GetProjection(size, size);
            const float distance = 1.5f;
            float depth = encoding == ForgeVolumeDepthEncoding.Reciprocal ? distance / (1 + distance) : -projection.M22 + projection.M23 / distance;
            opaque.SetFloat("OpaqueDepth", depth);
            using var sceneDepth = scene.GetDepthTexture();
            inspect.SetDepthTexture(sceneDepth);

            using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No frame acquired.");
            frame.SetView(view);
            frame.BeginPass(scene);
            frame.Draw(mesh, opaque);
            frame.EndPass();
            if (legacy)
            {
                volumes.Record(frame, scene, view, [
                    new(1, FMatrix4x4.Identity, new(2,2,2), ForgeVolumeShape.Box, 3, 5),
                    new(2, FMatrix4x4.TranslationMatrix(new(0,0,-2)), new(1,1,1), ForgeVolumeShape.Ellipsoid, 9, 7)
                ], encoding);
            }
            else
            {
                ForgeVolume[] sphereVolumes = [
                    new(1, FMatrix4x4.Identity, new(default,2), new(3,5)),
                    new(2, FMatrix4x4.TranslationMatrix(new(0,0,-2)), new(default,1), new(9,7))
                ];
                volumes.RecordVolumes(frame, scene, view, sphereVolumes, encoding);
            }
            frame.BeginPass(inspectedDepth);
            frame.Draw(mesh, inspect);
            frame.EndPass();
            frame.Present();

            var inside = volumes.ReadIntervalLayer(0);
            var overlapping = volumes.ReadIntervalLayer(1);
            Assert.That(inside[center + 2], Is.EqualTo(1));
            Assert.That(overlapping[center + 2], Is.EqualTo(2));
            Assert.That(BitConverter.UInt32BitsToSingle(inside[center]), Is.EqualTo(legacy ? 0f : view.NearPlane).Within(0.001));
            Assert.That(BitConverter.UInt32BitsToSingle(overlapping[center]), Is.EqualTo(1f).Within(0.001));
            Assert.That(BitConverter.UInt32BitsToSingle(inside[center + 1]), Is.EqualTo(distance).Within(0.001));
            Assert.That(BitConverter.UInt32BitsToSingle(overlapping[center + 1]), Is.EqualTo(distance).Within(0.001));
            Assert.That(volumes.ReadIntervalLayer(2)[center + 2], Is.Zero);

            var descriptors = volumes.ReadDescriptorTable();
            var secondHeader = checked((int)(overlapping[center + 3] * ForgeVolumePass.DescriptorWidth + 9) * 4);
            Assert.That(descriptors[secondHeader + 2], Is.EqualTo(9));
            Assert.That(descriptors[secondHeader + 3], Is.EqualTo(7));
            Assert.That(scene.ReadColorRgba8().Skip(center).Take(4), Is.EqualTo(new byte[] { 255,0,0,255 }));
            Assert.That(inspectedDepth.ReadColorRgba8()[center], Is.EqualTo(MathF.Round(depth * 255)).Within(1));
        }
        finally { ForgeLogging.SetCallback(null); }
        Assert.That(errors, Is.Empty);
    }
    [Test]
    public void SphereIntervalsMatchDoublePrecisionReferenceAcrossAffineAndFarCases()
    {
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires the native Forge integration environment.");
        var errors = new ConcurrentQueue<string>();
        ForgeLogging.SetCallback(message => { if (message.Level >= ForgeLogLevel.Error) errors.Enqueue(message.Message); });
        try
        {
            using var context = ForgeContext.CreateVulkan(true);
            using var window = context.OpenWindow(new() { Width = 32, Height = 32, Title = "Sphere intervals" });
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang);
            using var pass = new ForgeVolumePass(context, compiler);
            using var descriptorProbe = context.CreateMaterial(compiler.Compile(RuneShaderDefinition.Parse(ProbeSource), "InspectDescriptors"));
            using var probeMesh = context.CreateMesh([
                new ForgeVertex(new(-1,-1,0),new(0,0),new(0,0,1)),
                new ForgeVertex(new(3,-1,0),new(2,0),new(0,0,1)),
                new ForgeVertex(new(-1,3,0),new(0,2),new(0,0,1))], [0u,1u,2u]);
            const int size = 17;
            const int center = (size / 2 * size + size / 2) * 4;
            using var scene = context.CreateRenderTarget(new(size, size) { DepthFormat = ForgeRenderTargetDepthFormat.Depth32FloatStencil8 });
            using var descriptorProbeTarget = context.CreateRenderTarget(new(size, size) { DepthFormat = ForgeRenderTargetDepthFormat.None });
            var volume = new ForgeVolume(1, FMatrix4x4.Identity, new(default, 1), new(13, 4));
            var view = new ForgeView { FarPlane = 2_000_000 };
            Check("outside", Place(0,0,-5), new(default,1));
            Check("miss", Place(2,0,-5), new(default,1));
            Check("tangent", Place(1,0,-5), new(default,1));
            Check("behind", Place(0,0,3), new(default,1));
            Check("inside", FMatrix4x4.Identity, new(default,2));
            Check("on boundary", Place(0,0,-2), new(default,2));
            Check("near straddle", Place(0,0,-0.15f), new(default,0.12f));
            Check("before near", Place(0,0,-0.03f), new(default,0.045f));
            Check("near but outside the frustum", Place(100,0,-0.1f), new(default,1));
            Assert.That(pass.ReadDescriptorTable()[36], Is.EqualTo(1), "Offscreen spheres remain available for spatial queries.");
            var probe = descriptorProbeTarget.ReadColorRgba8();
            Assert.That(probe[center..(center + 4)], Is.EqualTo(new byte[] { 1, 1, 0, 0 }));
            Record([]);
            probe = descriptorProbeTarget.ReadColorRgba8();
            Assert.That(probe[center..(center + 4)], Is.EqualTo(new byte[] { 0, 0, 0, 0 }));
            Check("local center", Place(-0.4f,0,-4), new(new(0.4f,0,-1),1));
            Check("uniform scale", new(2,0,0,0, 0,2,0,0, 0,0,2,-5, 0,0,0,1), new(default,1));
            Check("reflected, sheared and scaled", new(-2,0,0.2f,0, 0,3,0,0, 0.1f,0,4,-10, 0,0,0,1), new(default,1));
            Check("remote small sphere", Place(0,0,-1_000_000), new(default,0.75f));
            Check("large radius", Place(0,0,-800_000), new(default,400_000));
            Check("near tangent", Place(0.999f,0,-12), new(default,1));
            Check("render distance", Place(0,0,-7), new(default,2), 6);
            Check("outside render distance", Place(0,0,-7), new(default,2), 4);
            view = view with { View = Place(-10_000_000,0,0) };
            Check("large coordinate camera", Place(10_000_000,0,-5), new(default,1));

            view = new ForgeView();
            var overlap = Enumerable.Range(1, 6).Reverse().Select(id =>
                new ForgeVolume((uint)id, Place(0,0,-3), new(default,1), new(13, (uint)id))).ToArray();
            Record(overlap);
            for (var layer = 0; layer <= ForgeVolumePass.IntervalCapacity; layer++)
                Assert.That(pass.ReadIntervalLayer(layer)[center + 2], Is.EqualTo((uint)layer + 1));
            overlap[5].Enabled = false;
            Record(overlap.Skip(1).ToArray());
            Assert.That(pass.ReadIntervalLayer(0)[center + 2], Is.EqualTo(2u));
            Assert.That(pass.ReadIntervalLayer(ForgeVolumePass.IntervalCapacity)[center + 2], Is.Zero);

            using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("No validation frame."))
            {
                volume.Transform = default;
                Assert.Throws<ArgumentException>((Action)(() => pass.RecordVolumes(frame, scene, view, [volume])));
                volume.Transform = FMatrix4x4.Identity;
                volume.Bounds = new(default, float.NaN);
                Assert.Throws<ArgumentException>((Action)(() => pass.RecordVolumes(frame, scene, view, [volume])));
            }

            void Record(IReadOnlyList<ForgeVolume> items, float? maximum = null)
            {
                using var frame = window.BeginFrame() ?? throw new InvalidOperationException("No volume frame.");
                frame.SetView(view);
                frame.BeginPass(scene);
                frame.EndPass();
                pass.RecordVolumes(frame, scene, view, items, maximumDistance: maximum);
                pass.Bind(descriptorProbe);
                frame.BeginPass(descriptorProbeTarget);
                frame.Draw(probeMesh, descriptorProbe);
                frame.EndPass();
                frame.Present();
            }

            void Check(string label, FMatrix4x4 transform, BoundingSphere bounds, float? maximum = null)
            {
                volume.Transform = transform;
                volume.Bounds = bounds;
                Record([volume], maximum);
                var actual = pass.ReadIntervalLayer(0);
                if (Reference(view, transform, bounds, maximum) is not { } expected)
                {
                    Assert.That(actual[center + 2], Is.Zero, label);
                    return;
                }
                Assert.That(actual[center + 2], Is.EqualTo(volume.Id), label);
                var tolerance = Math.Max(0.001, expected.Exit * 1.5e-7);
                Assert.That(BitConverter.UInt32BitsToSingle(actual[center]), Is.EqualTo(expected.Entry).Within(tolerance), label);
                Assert.That(BitConverter.UInt32BitsToSingle(actual[center + 1]), Is.EqualTo(expected.Exit).Within(tolerance), label);
                var table = pass.ReadDescriptorTable();
                Assert.That(BitConverter.UInt32BitsToSingle(table[32]), Is.EqualTo(bounds.Center.X), label);
                Assert.That(BitConverter.UInt32BitsToSingle(table[35]), Is.EqualTo(bounds.Radius), label);
                Assert.That(table[38], Is.EqualTo(13u), label);
                Assert.That(table[39], Is.EqualTo(4u), label);
            }
        }
        finally { ForgeLogging.SetCallback(null); }
        Assert.That(errors, Is.Empty);
    }

    private static FMatrix4x4 Place(float x, float y, float z) => FMatrix4x4.TranslationMatrix(new(x,y,z));

    private static (double Entry, double Exit)? Reference(ForgeView view, FMatrix4x4 transform, BoundingSphere sphere, float? maximum)
    {
        var viewToLocal = (Double(view.View) * Double(transform)).Inverse;
        var origin = viewToLocal * new IgdrasilEngine.Engine.Mathematics.Vectors.DVector4(0,0,0,1);
        var direction = viewToLocal * new IgdrasilEngine.Engine.Mathematics.Vectors.DVector4(0,0,-1,0);
        var (x,y,z) = (origin.X - sphere.Center.X, origin.Y - sphere.Center.Y, origin.Z - sphere.Center.Z);
        var a = direction.X*direction.X + direction.Y*direction.Y + direction.Z*direction.Z;
        var b = x*direction.X + y*direction.Y + z*direction.Z;
        var c = x*x + y*y + z*z - (double)sphere.Radius*sphere.Radius;
        var discriminant = b*b - a*c;
        if (discriminant <= 0) return null;
        var entry = Math.Max(view.NearPlane, (-b - Math.Sqrt(discriminant)) / a);
        var exit = Math.Min(Math.Min(view.FarPlane, maximum ?? float.MaxValue), (-b + Math.Sqrt(discriminant)) / a);
        return exit > entry ? (entry, exit) : null;

        static DMatrix4x4 Double(FMatrix4x4 m) => new(m.M00,m.M01,m.M02,m.M03, m.M10,m.M11,m.M12,m.M13,
            m.M20,m.M21,m.M22,m.M23, m.M30,m.M31,m.M32,m.M33);
    }

}

