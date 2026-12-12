using System.Runtime.InteropServices;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Mathematics.Vectors;
using IgdrasilEngine.Engine.Rendering;
using IgdrasilEngine.Engine.Rendering.Components;
using IgdrasilEngine.Engine.SceneManagement;
using IgdrasilEngine.Engine.Transformables;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class SceneLightingTests
{
    [Test]
    public void LightAbiIsFourExplicitVectorsWith64ByteArrayStride()
    {
        Assert.That(Marshal.SizeOf<ForgeLightData>(),Is.EqualTo(64));
        Assert.That(Marshal.OffsetOf<ForgeLightData>(nameof(ForgeLightData.PositionRange)).ToInt32(),Is.Zero);
        Assert.That(Marshal.OffsetOf<ForgeLightData>(nameof(ForgeLightData.DirectionType)).ToInt32(),Is.EqualTo(16));
        Assert.That(Marshal.OffsetOf<ForgeLightData>(nameof(ForgeLightData.ColorIntensity)).ToInt32(),Is.EqualTo(32));
        Assert.That(Marshal.OffsetOf<ForgeLightData>(nameof(ForgeLightData.Parameters)).ToInt32(),Is.EqualTo(48));
        Assert.That(MemoryMarshal.AsBytes(new ForgeLightData[2].AsSpan()).Length,Is.EqualTo(128));
    }

    [Test]
    public void CaptureUsesWorldTransformsAndIsIndependentOfLaterLightEdits()
    {
        var scene = new Scene();
        scene.Environment.AmbientColor = new(.2f,.3f,.4f); scene.Environment.AmbientIntensity = .5f;
        var parent = new FTransform3D { Position = new(10,20,30) };
        var transform = new FTransform3D { Position = new(1,2,3), Parent = parent, Scale = new(2,3,4) };
        var point = new PointLight { Range = 7, Color = new(.1f,.2f,.3f), Intensity = 4 };
        var entity = new Entity(); entity.AddComponent(transform); entity.AddComponent(point); scene.Entities.Add(entity);
        var directionalEntity = new Entity(); directionalEntity.AddComponent(new FTransform3D { Position = new(999,999,999) });
        directionalEntity.AddComponent(new DirectionalLight()); scene.Entities.Add(directionalEntity);
        var spotEntity = new Entity(); spotEntity.AddComponent(new FTransform3D()); var spot = new SpotLight();
        spot.SetAngles(.2f,.6f); spotEntity.AddComponent(spot); scene.Entities.Add(spotEntity);
        using var renderer = new SceneRenderer(); var captured = renderer.Capture(scene).Lighting;
        Assert.That(captured.ActiveLights.Length,Is.EqualTo(3));
        var lights = captured.ActiveLights.ToArray();
        Vector(lights[0].PositionRange,new(11,22,33,7));
        Vector(lights[0].DirectionType,new(0,0,0,1));
        Vector(lights[1].PositionRange,new(0,0,0,0));
        Vector(lights[1].DirectionType,new(0,0,-1,0));
        Assert.That(lights[2].Parameters.X,Is.EqualTo(MathF.Cos(.2f)));
        Assert.That(lights[2].Parameters.Y,Is.EqualTo(MathF.Cos(.6f)));
        Assert.That(lights[2].DirectionType.W,Is.EqualTo(2));
        Assert.That(captured.AmbientIntensity,Is.EqualTo(.5f));
        point.Enabled = false; directionalEntity.IsActive = false; scene.Entities.Remove(spotEntity);
        Assert.That(renderer.Capture(scene).Lighting.ActiveLights.Length,Is.Zero);
        Assert.That(captured.ActiveLights.Length,Is.EqualTo(3));
        point.Enabled = true; transform.Position = new(2,3,4);
        Assert.That(renderer.Capture(scene).Lighting.ActiveLights.Span[0].PositionRange.X,Is.EqualTo(12));
    }

    private static void Vector(FVector4 actual, FVector4 expected)
    {
        Assert.That(new[] { actual.X,actual.Y,actual.Z,actual.W },Is.EqualTo(new[] { expected.X,expected.Y,expected.Z,expected.W }).Within(.0001));
    }

    [Test]
    public void RotatedDirectionIgnoresTranslationAndSpotAnglesRoundTripAtomically()
    {
        var spot = new SpotLight(); spot.SetAngles(1.1f,1.3f);
        var bundle = new AssetBundle(); var id = Guid.NewGuid(); bundle.Serialize(id,spot);
        var serializer = new AssetBundleBinarySerializer();
        var loaded = (SpotLight)serializer.Deserialize(serializer.Serialize(bundle))!.Deserialize(id);
        Assert.That(loaded.InnerAngle,Is.EqualTo(1.1f)); Assert.That(loaded.OuterAngle,Is.EqualTo(1.3f));
        var entity = new Entity(); entity.AddComponent(loaded);
        entity.AddComponent(new FTransform3D { Position=new(100,200,300), Rotation=new FQuaternion(new FVector3(0,1,0),MathF.PI/2), Scale=new(2,3,4) });
        var scene = new Scene(); scene.Entities.Add(entity);
        using var renderer = new SceneRenderer(); var light = renderer.Capture(scene).Lighting.ActiveLights.Span[0];
        Vector(light.DirectionType,new(-1,0,0,2));
        Vector(light.PositionRange,new(100,200,300,10));
    }

    [Test]
    public void InvalidPhotometricInputsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => new PointLight { Range = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => new DirectionalLight { Intensity = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => new DirectionalLight { Color = new(float.NaN,1,1) }));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => new SpotLight().SetAngles(.6f,.2f)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => new SpotLight().SetAngles(0,MathF.PI/2)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => new SceneEnvironment { AmbientIntensity = float.PositiveInfinity }));
    }
}
