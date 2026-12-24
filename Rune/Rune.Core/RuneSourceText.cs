namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Immutable document snapshot with lossless UTF-16 positions and CRLF-aware lines.</summary>
public sealed class RuneSourceText
{
    private readonly int[] _starts;
    public string Document { get; }
    public string Text { get; }
    public int LineCount => _starts.Length;
    public RuneSourceText(string document, string text)
    {
        Document = document; Text = text;
        var starts = new List<int> { 0 };
        for (var index = 0; index < text.Length; index++) if (text[index] == '\n') starts.Add(index+1);
        _starts = starts.ToArray();
    }
    public string Line(int line)
    {
        line = Math.Clamp(line,0,_starts.Length-1);
        var end = line+1 < _starts.Length ? _starts[line+1] : Text.Length;
        return Text[_starts[line]..end].TrimEnd('\r','\n');
    }
    public int Offset(RunePosition position)
    {
        var line = Math.Clamp(position.Line,0,_starts.Length-1);
        return _starts[line] + Math.Clamp(position.Character,0,Line(line).Length);
    }
    public RunePosition Position(int offset)
    {
        offset = Math.Clamp(offset,0,Text.Length);
        var index = Array.BinarySearch(_starts,offset); if (index < 0) index = ~index-1;
        return new(index,Math.Min(offset-_starts[index],Line(index).Length));
    }
    public RuneRange LineRange(int line) => new(new(Math.Clamp(line,0,LineCount-1),0),new(Math.Clamp(line,0,LineCount-1),Line(line).Length));
    public string Replace(RuneRange range, string value)
    {
        var start=Offset(range.Start); var end=Offset(range.End);
        if (end < start) throw new ArgumentException("Inverted edit range.");
        return Text[..start]+value+Text[end..];
    }
}
