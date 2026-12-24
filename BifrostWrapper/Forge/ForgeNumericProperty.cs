using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>
/// Describes a numeric shader property in a Forge parameter layout, including its shader type and packed buffer location.
/// </summary>
/// <param name="Name">The shader property name.</param>
/// <param name="Type">The shader property type, expected to represent a numeric scalar, vector, or matrix value.</param>
/// <param name="Offset">The byte offset of the property within the packed property data buffer.</param>
/// <param name="RowStride">The byte distance between consecutive matrix rows in the packed property data buffer.</param>
internal readonly record struct ForgeNumericProperty(
    string Name,
    ShaderPropertyType Type,
    int Offset,
    int RowStride)
{
    /// <summary>
    /// Gets the number of columns in the numeric shape represented by this property.
    /// </summary>
    /// <value>
    /// The number of scalar components in each row of the property's numeric representation.
    /// </value>
    public int ComponentCount => ForgeParameterLayout.GetNumericShape(Type).Columns;

    /// <summary>
    /// Gets the row dimension of the numeric shape represented by this property.
    /// </summary>
    /// <value>
    /// The number of rows in the property's numeric representation; scalar and vector properties return 1.
    /// </value>
    public int MatrixSize => ForgeParameterLayout.GetNumericShape(Type).Rows;

    /// <summary>
    /// Gets a value indicating whether this numeric property represents a matrix shape.
    /// </summary>
    /// <value>
    /// true when the property has more than one row in its numeric representation; otherwise, false.
    /// </value>
    public bool IsMatrix => MatrixSize > 1;

    /// <summary>
    /// Gets a value indicating whether the numeric property represents a single scalar value.
    /// </summary>
    /// <value>
    /// true when the property is not a matrix and contains exactly one component; otherwise, false.
    /// </value>
    public bool IsScalar => !IsMatrix && ComponentCount == 1;

    /// <summary>
    /// Gets a value indicating whether the numeric property represents a vector shape.
    /// </summary>
    /// <value>
    /// true when the property is not a matrix and contains more than one scalar component; otherwise, false.
    /// </value>
    public bool IsVector => !IsMatrix && ComponentCount > 1;

    /// <summary>
    /// Gets the zero-based 16-byte slot that contains the start of this numeric property.
    /// </summary>
    /// <value>
    /// The packed property data slot derived from the property's byte offset.
    /// </value>
    public int Slot => Offset / 16;

    /// <summary>
    /// Gets the zero-based scalar component index where the property begins within its packed data slot.
    /// </summary>
    /// <value>
    /// The component offset within the 16-byte slot that contains the property's starting byte offset.
    /// </value>
    public int Component => Offset % 16 / sizeof(uint);

    /// <summary>
    /// Gets the byte offset of the specified numeric component within the packed property data buffer.
    /// </summary>
    /// <param name="row">The zero-based matrix row index, or 0 for scalar and vector properties.</param>
    /// <param name="column">The zero-based component column index within the row.</param>
    /// <returns>The byte offset of the specified component within the packed property data buffer.</returns>
    public int GetOffset(int row, int column) => Offset + row * RowStride + column * sizeof(uint);

    /// <summary>
    /// Formats a Slang expression that references a contiguous row of numeric property data in the packed buffer.
    /// </summary>
    /// <param name="offset">The byte offset of the row within the packed property data buffer.</param>
    /// <param name="columns">The number of numeric components to include in the formatted row expression.</param>
    /// <returns>A Slang expression referencing the requested row, including a component swizzle when the row does not cover a full aligned vector.</returns>
    internal static string FormatRow(int offset, int columns)
    {
        var data = $"_RunePropertyData[{offset / 16}]";
        var component = offset % 16 / sizeof(uint);
        return columns == 4 && component == 0 ? data : $"{data}.{"xyzw".Substring(component, columns)}";
    }

    /// <summary>
    /// Formats the specified matrix row, or the single row of a scalar or vector property, as a Slang property data expression.
    /// </summary>
    /// <param name="row">The zero-based row index to format.</param>
    /// <returns>A Slang expression that references the requested row in the packed property data buffer.</returns>
    internal string SlangRow(int row) => FormatRow(GetOffset(row, 0), ForgeParameterLayout.GetNumericShape(Type).Columns);

    /// <summary>
    /// Generates a Slang expression that accesses the specified row of this matrix property using a dynamic row index.
    /// </summary>
    /// <param name="index">The Slang expression that evaluates to the zero-based matrix row index.</param>
    /// <returns>A Slang expression that reads the requested matrix row from the packed property data buffer.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the numeric property is not a matrix.</exception>
    /// <exception cref="NotSupportedException">Thrown when the matrix row layout is not supported.</exception>
    internal string SlangDynamicRow(string index)
    {
        var (columns, rows, _) = ForgeParameterLayout.GetNumericShape(Type);
        if (rows == 1) throw new InvalidOperationException("Not a matrix property.");
        if (RowStride == 8 && Component == 0)
            return $"((({index}) == 0) ? {SlangRow(0)} : {SlangRow(1)})";
        if (RowStride != 16) throw new NotSupportedException("Unsupported matrix row layout.");
        var data = $"_RunePropertyData[{Slot} + ({index})]";
        return columns == 4 ? data : $"{data}.{"xyzw".Substring(Component, columns)}";
    }

    /// <summary>
    /// Builds a Slang expression that accesses a dynamically indexed component of this vector property.
    /// </summary>
    /// <param name="index">The Slang expression to use as the zero-based component index within the vector.</param>
    /// <returns>A Slang expression that reads the specified dynamic component from the packed property data buffer.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the property is not a vector property.</exception>
    internal string SlangDynamicComponent(string index)
    {
        var (columns, rows, _) = ForgeParameterLayout.GetNumericShape(Type);
        if (rows != 1 || columns == 1) throw new InvalidOperationException("Not a vector property.");
        return $"_RunePropertyData[{Slot}][{Component} + ({index})]";
    }
}
