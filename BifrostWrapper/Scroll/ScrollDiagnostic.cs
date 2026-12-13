namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Headless configuration error, shared by builds, runtime loading and editors.</summary>
public sealed record ScrollDiagnostic(string Code, string Message, ScrollLocation Location);
