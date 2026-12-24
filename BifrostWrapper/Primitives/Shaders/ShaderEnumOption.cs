namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>A named integer Enum choice. Labels are metadata; the shader receives only Value.</summary>
/// <param name="Label">Case-sensitive display/assignment label.</param>
/// <param name="Value">Exact Int/UInt value, represented losslessly as double.</param>
public sealed record ShaderEnumOption(string Label, double Value);
