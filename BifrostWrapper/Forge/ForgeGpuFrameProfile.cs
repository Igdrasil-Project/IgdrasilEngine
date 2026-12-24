using System.Text;
using IgdrasilEngine.Engine.Bifrost.Forge.Interop;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Latest completed captured GPU frame. Results are immutable and may lag rendering by several frames.</summary>
/// <param name="FrameSerial">Native window acquisition serial; cancelled/uncaptured frames leave gaps.</param>
/// <param name="DurationMilliseconds">GPU interval for recorded rendering commands, excluding CPU recording and presentation.</param>
/// <param name="Passes">Logical pass intervals in recording order; overlapping GPU intervals need not sum to the frame duration.</param>
/// <param name="DroppedProfiles">Cumulative captured results coalesced before delivery or discarded before pool reuse.</param>
public sealed record ForgeGpuFrameProfile(ulong FrameSerial, double DurationMilliseconds,
    IReadOnlyList<ForgeGpuPassTiming> Passes, ulong DroppedProfiles)
{
    internal static ForgeGpuFrameProfile FromNative(ForgeNativeGpuProfile header, ReadOnlySpan<ForgeNativeGpuPass> passes, ReadOnlySpan<byte> labels)
    {
        static bool ValidTime(double value) => double.IsFinite(value) && value >= 0;
        if (header.FrameSerial == 0 || !ValidTime(header.Milliseconds) || header.PassCount != passes.Length || header.LabelBytes != labels.Length)
            throw new ForgeException("Invalid GPU profile header.");
        var result = new ForgeGpuPassTiming[passes.Length];
        for (var index = 0; index < result.Length; index++)
        {
            var pass = passes[index];
            if (pass.PassIndex != index || pass.Kind > (uint)ForgeGpuPassKind.Compute || pass.Width == 0 || pass.Height == 0 ||
                !ValidTime(pass.Milliseconds) || (ulong)pass.LabelOffset+pass.LabelLength > (ulong)labels.Length)
                throw new ForgeException("Invalid GPU pass timing.");
            result[index] = new(Encoding.UTF8.GetString(labels.Slice((int)pass.LabelOffset,(int)pass.LabelLength)),
                pass.PassIndex,(ForgeGpuPassKind)pass.Kind,pass.Width,pass.Height,pass.Milliseconds);
        }
        return new(header.FrameSerial,header.Milliseconds,Array.AsReadOnly(result),header.DroppedProfiles);
    }
}
