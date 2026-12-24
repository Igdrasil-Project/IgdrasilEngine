namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Zero-based source range in an authored Scroll asset.</summary>
public sealed record ScrollLocation(string Document, int Line = 0, int Column = 0, int Length = 1);
