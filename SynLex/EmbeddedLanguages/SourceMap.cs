using System;
using System.Collections.Generic;
using System.Linq;

namespace SynLex.EmbeddedLanguages;

public readonly record struct TextSpan(int Offset, int Length);
public readonly record struct SourceSegment(int HostOffset, int VirtualOffset, int Length);

/// <summary>Maps unchanged UTF-16 slices. Generated text has no host location.</summary>
public sealed class SourceMap
{
    private readonly SourceSegment[] _segments;
    public SourceMap(IEnumerable<SourceSegment> segments)
    {
        _segments = segments.OrderBy(s => s.VirtualOffset).ToArray();
        foreach (var s in _segments)
            if (s.HostOffset < 0 || s.VirtualOffset < 0 || s.Length <= 0 ||
                s.HostOffset > int.MaxValue - s.Length || s.VirtualOffset > int.MaxValue - s.Length)
                throw new ArgumentException("Invalid source segment.");
        Validate(_segments, s => s.VirtualOffset);
        Validate(_segments.OrderBy(s => s.HostOffset), s => s.HostOffset);
    }
    private static void Validate(IEnumerable<SourceSegment> segments, Func<SourceSegment,int> start)
    {
        int end = 0;
        foreach (var s in segments)
        {
            if (start(s) < end) throw new ArgumentException("Overlapping source segments.");
            end = start(s) + s.Length;
        }
    }
    public TextSpan? ToHost(TextSpan span) => Map(span, false);
    public TextSpan? ToVirtual(TextSpan span) => Map(span, true);
    private TextSpan? Map(TextSpan span, bool reverse)
    {
        if (span.Offset < 0 || span.Length < 0) return null;
        TextSpan? result = null;
        foreach (var s in _segments)
        {
            int from = reverse ? s.HostOffset : s.VirtualOffset;
            int to = reverse ? s.VirtualOffset : s.HostOffset;
            if (span.Offset < from || span.Offset - from > s.Length || span.Length > s.Length - (span.Offset - from)) continue;
            var mapped = new TextSpan(to + (span.Offset - from), span.Length);
            if (result.HasValue && result.Value != mapped) return null;
            result = mapped;
        }
        return result;
    }
}

public sealed record EmbeddedRegion(string Language, TextSpan HostSpan, string VirtualDocument, SourceMap Map);

public static class EmbeddedRouter
{
    public static EmbeddedRegion? At(IEnumerable<EmbeddedRegion> regions, int offset) => regions
        .Where(r => offset >= r.HostSpan.Offset && (long)offset < (long)r.HostSpan.Offset + r.HostSpan.Length)
        .OrderBy(r => r.HostSpan.Length).FirstOrDefault();
}
