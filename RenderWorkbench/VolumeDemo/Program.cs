using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

var verify = args.Contains("--verify");
var validationErrors = new ConcurrentQueue<string>();
ForgeLogging.SetCallback(message =>
{
    if (message.Category == "Vulkan" && message.Level == ForgeLogLevel.Error)
    {
        validationErrors.Enqueue(message.Message);
        Console.Error.WriteLine(message.Message);
    }
});
var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC"));

using (var context = ForgeContext.CreateVulkan(validation: true))
using (var window = context.OpenWindow(new()
{
    Title = "Forge volume rendering", Width = verify ? 128u : 960u, Height = verify ? 128u : 640u,
    Resizable = !verify
}))
using (var pass = new ForgeVolumePass(context, compiler))
using (var quad = context.CreateMesh(
    [new(new(-1,-1,0), default, default), new(new(1,-1,0), default, default),
     new(new(1,1,0), default, default), new(new(-1,1,0), default, default)],
    [0,1,2,0,2,3]))
using (var opaque = context.CreateMaterial(LoadShader("Opaque"), compiler, "Opaque"))
using (var debug = ForgeVolumePass.CreateDebugMaterial(context, compiler))
{
    using var white = context.GetDefaultTexture("white");
    opaque.SetTexture(white);
    if (verify) Verify(context, window, pass, quad, opaque, debug);
    else RunDemo(context, window, pass, quad, opaque, debug);
}

if (!validationErrors.IsEmpty)
    throw new InvalidOperationException($"Vulkan validation reported {validationErrors.Count} errors.");
if (verify) Console.WriteLine("VOLUME_GPU_VERIFICATION_OK");

void Verify(ForgeContext context, ForgeWindow window, ForgeVolumePass pass, ForgeMesh quad, ForgeMaterial opaque, ForgeMaterial debug)
{
    const uint size = 65;
    const int center = (32 * 65 + 32) * 4;
    using var scene = context.CreateRenderTarget(new(size, size));
    using var before = CreateProbeTarget(context, size);
    using var after = CreateProbeTarget(context, size);
    using var result = CreateProbeTarget(context, size);
    using var debugTarget = context.CreateRenderTarget(new(size, size) { DepthFormat = ForgeRenderTargetDepthFormat.None });
    using var sceneProbe = context.CreateMaterial(LoadShader("Probe"), compiler, "Scene");
    using var volumeProbe = context.CreateMaterial(LoadShader("Probe"), compiler, "Volume");
    // All UIntTexture2D slots require bindings, including in the Scene pass that ignores them.
    using var placeholder = result.GetColorTexture();
    for (var layer = 0; layer <= ForgeVolumePass.IntervalCapacity; layer++)
        sceneProbe.SetTexture($"VolumeIntervals{layer}", placeholder);
    sceneProbe.SetTexture("VolumeDescriptors", placeholder);
    var view = new ForgeView();
    var volumes = new[]
    {
        new ForgeVolumeDescriptor(50, At(-5), new(1,1,0.5f)),
        new ForgeVolumeDescriptor(30, At(-4), new(2,2,2)),
        new ForgeVolumeDescriptor(10, At(-0.25f), new(1,1,1)),
        new ForgeVolumeDescriptor(20, At(-4), new(1,1,1), ForgeVolumeShape.Ellipsoid, 9, 1234),
        new ForgeVolumeDescriptor(0xF1234567, At(-7), new(1,1,3))
    };

    foreach (var depth in new[] { -1f, 3.5f, 4f })
    {
        Need(window.Update(), "The verification window closed.");
        var encoding = depth == 4 ? ForgeVolumeDepthEncoding.Reciprocal : ForgeVolumeDepthEncoding.Perspective;
        using var frame = window.BeginFrame() ?? throw new InvalidOperationException("Failed to acquire verification frame.");
        frame.SetView(view);
        frame.BeginPass(scene);
        if (depth > 0)
        {
            opaque.SetFloat("SurfaceZ", depth);
            opaque.SetBool("Reciprocal", encoding == ForgeVolumeDepthEncoding.Reciprocal);
            frame.Draw(quad, opaque);
        }
        frame.EndPass();

        using var color = scene.GetColorTexture();
        using var opaqueDepth = scene.GetDepthTexture();
        sceneProbe.SetTexture(color);
        sceneProbe.SetDepthTexture(opaqueDepth);
        Draw(frame, result, quad, null);
        Draw(frame, before, quad, sceneProbe);
        pass.Record(frame, scene, view, volumes, encoding);
        Draw(frame, after, quad, sceneProbe);
        pass.Bind(volumeProbe);
        Draw(frame, result, quad, volumeProbe);
        pass.Bind(debug);
        debug.SetTexture(color);
        debug.SetUInt("DebugMode", 6);
        Draw(frame, debugTarget, quad, debug);
        frame.Present();

        Need(before.ReadColorUint32().SequenceEqual(after.ReadColorUint32()), "Original Scene Color or Scene Depth changed.");
        CheckLayer(pass, center, 0, 10, 0, 1.25f);
        CheckLayer(pass, center, 1, 30, 2, depth > 0 ? depth : 6);
        CheckLayer(pass, center, 2, 20, 3, depth > 0 ? depth : 5);
        if (depth < 0)
        {
            CheckLayer(pass, center, 3, 0xF1234567, 4, 10);
            CheckLayer(pass, center, 4, 50, 4.5f, 5.5f);
        }
        else
        {
            var hidden = pass.ReadIntervalLayer(3);
            Need(hidden[center + 2] == 0,
                $"Opaque depth {depth} must discard hidden volume {hidden[center + 2]} ({BitConverter.UInt32BitsToSingle(hidden[center]):R} to {BitConverter.UInt32BitsToSingle(hidden[center + 1]):R}).");
            Need(pass.ReadIntervalLayer(4)[center + 2] == 0, "Overflow must clear between frames.");
        }

        var descriptor = pass.ReadDescriptorTable();
        var row = 3 * ForgeVolumePass.DescriptorWidth * 4;
        Near(descriptor[row + 11], -4, "LocalToWorld translation");
        Near(descriptor[row + 27], 4, "WorldToLocal translation");
        Need(descriptor[row + 36] == 20 && descriptor[row + 37] == 1 &&
            descriptor[row + 38] == 9 && descriptor[row + 39] == 1234, "Descriptor medium or shape mismatch.");

        var shader = result.ReadColorUint32();
        Need(shader[center] == (depth < 0 ? 772u : 515u), "Rune interval count, overflow or camera ray mismatch.");
        Need(shader[center + 1] == (depth < 0 ? 0xF1234567u : 20u), "Rune descriptor lookup returned a wrong volume ID.");
        Need(shader[center + 2] == (depth < 0 ? 0u : 1234u), "Rune descriptor lookup returned a wrong medium parameter index.");
        if (depth > 0) Near(shader[center + 3], depth, "Rune opaque distance");
        else Need(float.IsPositiveInfinity(BitConverter.UInt32BitsToSingle(shader[center + 3])), "Clear depth should report infinity.");
    }

    // Equal entries are ordered by ID, even when both volumes contain the eye.
    var tied = new[]
    {
        new ForgeVolume(9, At(0), new(default,2), new(0,0)),
        new ForgeVolume(2, At(0), new(default,1), new(0,0))
    };
    using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("Failed to acquire tie verification frame."))
    {
        frame.SetView(view);
        Draw(frame, scene, quad, null);
        pass.RecordVolumes(frame, scene, view, tied);
        frame.Present();
    }
    CheckLayer(pass, center, 0, 2, view.NearPlane, 1);
    CheckLayer(pass, center, 1, 9, view.NearPlane, 2);
    Need(pass.ReadIntervalLayer(2)[center + 2] == 0, "Unused layers must be empty.");

    // Nonuniform scale, rotation, shear and reflection preserve world-distance intervals.
    var transform = new FMatrix4x4(-2, 0.4f, 0, 0, 0, 1.5f, 0, 0, 0, 0, 2, -6, 0, 0, 0, 1)
        * FMatrix4x4.RotationMatrixZ(0.45f);
    var affine = new ForgeVolume(71, transform, new(default,1), new(0,0));
    using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("Failed to acquire affine verification frame."))
    {
        frame.SetView(view);
        Draw(frame, scene, quad, null);
        pass.RecordVolumes(frame, scene, view, [affine]);
        frame.Present();
    }
    CheckLayer(pass, center, 0, 71, 4, 8);
    Need(pass.ReadIntervalLayer(0)[2] == 0, "A ray outside the transformed ellipsoid reported a hit.");

    using (var frame = window.BeginFrame() ?? throw new InvalidOperationException("Failed to acquire empty verification frame."))
    {
        frame.SetView(view);
        Draw(frame, scene, quad, null);
        pass.Record(frame, scene, view, []);
        frame.Present();
    }
    Need(pass.ReadIntervalLayer(0).All(value => value == 0), "Empty volume captures must clear earlier intervals.");
}

static void RunDemo(ForgeContext context, ForgeWindow window, ForgeVolumePass pass, ForgeMesh quad, ForgeMaterial opaque, ForgeMaterial debug)
{
    Console.WriteLine("1–9 and 0 switch debug mode. [ and ] select interval. C switches between inside and outside.");
    var mode = 5u;
    var selected = 0u;
    var inside = false;
    ForgeRenderTarget? scene = null;
    try
    {
        while (window.Update())
        {
            foreach (var input in window.DrainInput())
            {
                if (input.Type != ForgeInputEventType.Key || input.Action != 1) continue;
                if (input.Code is >= 49 and <= 57) mode = (uint)(input.Code - 49);
                if (input.Code == 48) mode = 9;
                if (input.Code == 67) inside = !inside;
                if (input.Code == 91 && selected > 0) selected--;
                if (input.Code == 93 && selected + 1 < ForgeVolumePass.IntervalCapacity) selected++;
            }
            using var frame = window.BeginFrame();
            if (frame is null) continue;
            var (width, height) = frame.Size;
            if (scene is null || scene.Options.Width != width || scene.Options.Height != height)
            {
                scene?.Dispose();
                scene = context.CreateRenderTarget(new(width, height));
            }
            var view = new ForgeView { View = FMatrix4x4.TranslationMatrix(new(0,0,inside ? 3.25f : 0)) };
            frame.SetView(view);
            opaque.SetFloat("Width", 0.65f);
            opaque.SetFloat("SurfaceZ", inside ? 1f : 4.25f);
            Draw(frame, scene, quad, opaque);
            ForgeVolume[] volumes =
            [
                new(17, At(-4), new(default,1.4f), new(0,0)),
                new(21, FMatrix4x4.TranslationMatrix(new(-0.7f,0,-5)), new(default,1.2f), new(1,0)),
                new(38, FMatrix4x4.TranslationMatrix(new(0.8f,0.3f,-5.5f)), new(default,1.3f), new(1,1)),
                new(40, At(-6), new(default,1.15f), new(2,0)),
                new(58, At(-6.25f), new(default,1.25f), new(2,1))
            ];
            pass.RecordVolumes(frame, scene, view, volumes);
            pass.Bind(debug);
            using var color = scene.GetColorTexture();
            debug.SetTexture(color);
            debug.SetUInt("DebugMode", mode);
            debug.SetUInt("IntervalIndex", selected);
            Draw(frame, null, quad, debug);
            frame.Present();
        }
    }
    finally { scene?.Dispose(); }
}

static FMatrix4x4 At(float z) => FMatrix4x4.TranslationMatrix(new FVector3(0, 0, z));
static RuneShaderDefinition LoadShader(string name) =>
    new(Path.Combine(AppContext.BaseDirectory, "Assets", name + ".rune"));
static ForgeRenderTarget CreateProbeTarget(ForgeContext context, uint size) => context.CreateRenderTarget(new(size, size)
{
    ColorFormat = ForgeRenderTargetColorFormat.Rgba32Uint,
    DepthFormat = ForgeRenderTargetDepthFormat.None
});
static void Draw(ForgeFrame frame, ForgeRenderTarget? target, ForgeMesh quad, ForgeMaterial? material)
{
    frame.BeginPass(target);
    if (material is not null) frame.Draw(quad, material);
    frame.EndPass();
}
static void CheckLayer(ForgeVolumePass pass, int center, int layer, uint id, float enter, float exit)
{
    var pixels = pass.ReadIntervalLayer(layer);
    Need(pixels[center + 2] == id, $"Layer {layer} expected volume {id}, received {pixels[center + 2]}.");
    Near(pixels[center], enter, $"Layer {layer} entry distance");
    Near(pixels[center + 1], exit, $"Layer {layer} exit distance");
}
static void Near(uint bits, float expected, string name)
{
    var actual = BitConverter.UInt32BitsToSingle(bits);
    Need(MathF.Abs(actual - expected) < 0.003f, $"{name} expected {expected}, received {actual}.");
}
static void Need(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
