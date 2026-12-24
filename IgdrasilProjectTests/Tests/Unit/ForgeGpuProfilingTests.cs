using System.Runtime.InteropServices;
using System.Text;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Forge.Interop;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ForgeGpuProfilingTests
{
    [Test]
    public void ProfileAbiLayoutIsFixedWidthAndLabelsAreCopiedAsUtf8()
    {
        Assert.That(Marshal.SizeOf<ForgeNativeGpuProfile>(),Is.EqualTo(32));
        Assert.That(Marshal.SizeOf<ForgeNativeGpuPass>(),Is.EqualTo(32));
        Assert.That(Marshal.OffsetOf<ForgeNativeGpuProfile>(nameof(ForgeNativeGpuProfile.PassCount)).ToInt32(),Is.EqualTo(24));
        Assert.That(Marshal.OffsetOf<ForgeNativeGpuPass>(nameof(ForgeNativeGpuPass.LabelOffset)).ToInt32(),Is.EqualTo(24));
        var labels = Encoding.UTF8.GetBytes("Камера/SSR");
        var header = new ForgeNativeGpuProfile { FrameSerial = 42, Milliseconds = 2.5, DroppedProfiles = 3, PassCount = 1, LabelBytes = (uint)labels.Length };
        var rows = new[] { new ForgeNativeGpuPass { Milliseconds = .5, Width = 17, Height = 31, LabelLength = (uint)labels.Length } };
        var result = ForgeGpuFrameProfile.FromNative(header,rows,labels);
        Array.Fill(labels,(byte)0); rows[0].Milliseconds = 99;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.FrameSerial,Is.EqualTo(42));
            Assert.That(result.DroppedProfiles,Is.EqualTo(3));
            Assert.That(result.Passes[0].Name,Is.EqualTo("Камера/SSR"));
            Assert.That(result.Passes[0].DurationMilliseconds,Is.EqualTo(.5));
            Assert.That(result.Passes[0].Width,Is.EqualTo(17));
        }
    }

    [Test]
    public void ProfileDecoderRejectsCorruptRowsAndHeader()
    {
        var header = new ForgeNativeGpuProfile { FrameSerial = 1, PassCount = 1 };
        var row = new ForgeNativeGpuPass { Width = 1, Height = 1 };
        Assert.Throws<ForgeException>((Action)(() => ForgeGpuFrameProfile.FromNative(header,[row],new byte[1])));
        row.LabelLength = uint.MaxValue;
        Assert.Throws<ForgeException>((Action)(() => ForgeGpuFrameProfile.FromNative(header,[row],[])));
        row.LabelLength = 0; row.Milliseconds = double.NaN;
        Assert.Throws<ForgeException>((Action)(() => ForgeGpuFrameProfile.FromNative(header,[row],[])));
    }

    [TestCase(0u,1d,false)]
    [TestCase(65u,1d,false)]
    [TestCase(32u,0d,false)]
    [TestCase(32u,double.NaN,false)]
    [TestCase(36u,1d,true)]
    [TestCase(64u,.5,true)]
    public void QueueCapabilityRequiresValidBitsAndPeriod(uint bits, double period, bool supported)
        => Assert.That(new ForgeGpuTimestampSupport(bits,period).IsSupported,Is.EqualTo(supported));
}
