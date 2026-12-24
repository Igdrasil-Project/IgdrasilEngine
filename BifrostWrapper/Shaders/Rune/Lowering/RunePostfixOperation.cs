namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;

internal readonly record struct RunePostfixOperation(
    bool IsIndex,
    string Member,
    int InnerStart,
    int InnerEnd);
