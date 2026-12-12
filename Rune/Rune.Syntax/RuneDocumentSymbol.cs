using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.RuneTooling.Syntax;

/// <summary>Hierarchical source navigation node, retained even for incomplete documents.</summary>
public sealed class RuneDocumentSymbol(string name,string category,int kind,RuneRange range,RuneRange selectionRange)
{
    public string Name { get; }=name;
    public string Category { get; }=category;
    public int Kind { get; }=kind;
    public RuneRange Range { get; internal set; }=range;
    public RuneRange SelectionRange { get; }=selectionRange;
    public List<RuneDocumentSymbol> Children { get; }=[];
}
