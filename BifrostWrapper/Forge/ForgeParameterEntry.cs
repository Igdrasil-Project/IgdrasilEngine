using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

internal readonly record struct ForgeParameterEntry(
    ShaderPropertyDefinition Property,
    int Offset,
    int Texture,
    int RowStride = 0)
{
    public int Slot => Offset / 16;
    public int Component => Offset % 16 / sizeof(uint);

    public int GetOffset(int row, int column) =>
        Offset + row * RowStride + column * sizeof(uint);
}