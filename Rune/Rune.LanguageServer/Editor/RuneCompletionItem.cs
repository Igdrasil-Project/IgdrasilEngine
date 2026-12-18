namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Editor-neutral completion with LSP-compatible kind.</summary>
public sealed record RuneCompletionItem(string Label,string Detail,string Documentation,int Kind=14,string? InsertText=null,int InsertTextFormat=1);
