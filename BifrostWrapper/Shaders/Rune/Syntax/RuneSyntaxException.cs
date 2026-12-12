namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

/// <summary>Strict parsing failure retaining its original zero-based source line for tooling.</summary>
public sealed class RuneSyntaxException(string message, int line, Exception? inner = null) : FormatException(message,inner)
{
    public int Line { get; } = Math.Max(0,line);
}
