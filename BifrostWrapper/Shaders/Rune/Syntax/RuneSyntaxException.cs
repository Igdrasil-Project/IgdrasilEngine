namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

/// <summary>Strict parsing failure retaining its original zero-based source line for tooling.</summary>
public sealed class RuneSyntaxException(string message, int line, Exception? inner = null, int column = 0, int length = 0) : FormatException(message,inner)
{
    public int Line { get; } = Math.Max(0,line);
    /// <summary>Zero-based UTF-16 column; zero with Length zero denotes the whole line.</summary>
    public int Column { get; } = Math.Max(0,column);
    /// <summary>Source span length, or zero to highlight the whole line.</summary>
    public int Length { get; } = Math.Max(0,length);
}
