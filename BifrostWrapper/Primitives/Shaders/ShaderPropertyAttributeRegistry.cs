namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Single source of truth for supported non-executable property attributes.</summary>
public static class ShaderPropertyAttributeRegistry
{
    /// <summary>Immutable built-in contracts. New attribute semantics do not require lexer changes.</summary>
    public static IReadOnlyList<ShaderAttributeDescriptor> Attributes { get; } = Array.AsReadOnly(new ShaderAttributeDescriptor[]
    {
        new("Range",ShaderAttributeCategory.Constraint,"Range(min, max)","Inclusive numeric range; vectors are checked component-wise.","number",2,2,"numeric"),
        new("Min",ShaderAttributeCategory.Constraint,"Min(value)","Inclusive lower bound.","number",1,1,"numeric"),
        new("Max",ShaderAttributeCategory.Constraint,"Max(value)","Inclusive upper bound.","number",1,1,"numeric"),
        new("NonZero",ShaderAttributeCategory.Constraint,"NonZero","Rejects zero components.","none",0,0,"numeric"),
        new("Finite",ShaderAttributeCategory.Constraint,"Finite","Rejects NaN and infinity; Forge floating parameters are always finite.","none",0,0,"numeric"),
        new("Enum",ShaderAttributeCategory.Constraint,"Enum(value, ...)","Numbers; or Int/UInt labels assigned 0,1,...; or explicit \"Label\" = integer entries. Labels and values must be unique. GPU values remain numeric; Clamp never selects a different Enum option. Legacy comma pairs are read and emitted with '='.","enum",1,int.MaxValue,"scalar"),
        new("PowerOfTwo",ShaderAttributeCategory.Constraint,"PowerOfTwo","Requires a positive integer power of two.","none",0,0,"integer"),
        new("Clamp",ShaderAttributeCategory.Policy,"Clamp","Explicitly clamps numeric bounds only. Other constraints still reject invalid values.","none",0,0,"numeric"),
        new("DisplayName",ShaderAttributeCategory.Presentation,"DisplayName(text)","Editor display label.","string",1,1,"any"),
        new("Tooltip",ShaderAttributeCategory.Documentation,"Tooltip(text)","Property documentation.","string",1,1,"any"),
        new("Group",ShaderAttributeCategory.Presentation,"Group(text)","Editor group.","string",1,1,"any"),
        new("Color",ShaderAttributeCategory.Presentation,"Color","Color editor hint; no shader transform.","none",0,0,"color"),
        new("HDR",ShaderAttributeCategory.Presentation,"HDR","HDR color editor hint; no tone mapping or clamping.","none",0,0,"color"),
        new("Step",ShaderAttributeCategory.Presentation,"Step(value)","Positive editor step; assignments are not quantized.","number",1,1,"numeric"),
        new("Logarithmic",ShaderAttributeCategory.Presentation,"Logarithmic","Logarithmic editor scale; requires finite positive bounds.","none",0,0,"numeric"),
        new("Hidden",ShaderAttributeCategory.Presentation,"Hidden","Hide in material editors; runtime setters remain available.","none",0,0,"any"),
        new("ReadOnly",ShaderAttributeCategory.Presentation,"ReadOnly","Read-only editor hint; does not prohibit runtime updates.","none",0,0,"any"),
        new("Unit",ShaderAttributeCategory.Presentation,"Unit(text)","Display units; no numeric conversion.","string",1,1,"numeric"),
        new("SRGB",ShaderAttributeCategory.Resource,"SRGB","Requires an sRGB sampled view; no silent reinterpretation.","none",0,0,"floatTexture"),
        new("Linear",ShaderAttributeCategory.Resource,"Linear","Requires a linear sampled view.","none",0,0,"texture"),
        new("NormalMap",ShaderAttributeCategory.Resource,"NormalMap","Requires a linear view; normal encoding remains developer-defined.","none",0,0,"floatTexture"),
        new("NoMipmaps",ShaderAttributeCategory.Resource,"NoMipmaps","Requires a single mip level.","none",0,0,"texture")
    });
    /// <summary>Resolves an exact, case-sensitive registered name.</summary>
    public static ShaderAttributeDescriptor? Find(string name) => Attributes.FirstOrDefault(item => item.Name == name);
}
