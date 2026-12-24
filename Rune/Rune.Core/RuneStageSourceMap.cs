namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Original embedded body location and per-line indentation removed by the shared runtime parser.</summary>
public sealed record RuneStageSourceMap(string Document, int FirstLine, IReadOnlyList<int> RemovedColumns)
{
    /// <summary>Generated preamble line count; user code follows an original-document #line directive.</summary>
    public int GeneratedPrefixLines { get; init; }
    public RuneRange Range => new(new(FirstLine,0),new(FirstLine+Math.Max(0,RemovedColumns.Count-1),0));
    public string RestoreIndentation(string code)
    {
        var lines=code.Replace("\r\n","\n",StringComparison.Ordinal).Split('\n');
        return string.Join('\n',lines.Select((line,index) => new string(' ',index < RemovedColumns.Count ? RemovedColumns[index] : 0)+line));
    }
}
