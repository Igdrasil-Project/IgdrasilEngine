namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Related declaration or generated-source context for a diagnostic.</summary>
public sealed record RuneRelatedLocation(string Document, RuneRange Range, string Message);
