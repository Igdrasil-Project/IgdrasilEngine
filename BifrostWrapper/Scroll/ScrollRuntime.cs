using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Adapters to existing Forge resources. Every creation owns independent parameter/descriptor state.</summary>
public static class ScrollRuntime
{
    /// <summary>Creates a caller-owned render/compute pass pipeline using the existing compiler and schedule.</summary>
    /// <param name="context">Owning Forge context.</param>
    /// <param name="scroll">Validated configuration.</param>
    /// <param name="compiler">Existing compiler (including its configured artifact cache).</param>
    /// <param name="textures">Returns borrowed asset textures; assignments retain their handles.</param>
    public static ForgeRenderPipeline CreateRenderPipeline(this ForgeContext context, ResolvedScroll scroll, ForgeMaterialCompiler compiler, Func<string, ShaderPropertyDefinition, ForgeTexture> textures)
    {
        if (scroll.InstanceType != "Pipeline") throw new NotSupportedException($"No Forge adapter for Scroll type '{scroll.InstanceType}'.");
        // Validate the portable Forge subset before allocating resources (Rune also supports String/Double).
        _ = new ForgeParameterLayout(scroll.ShaderDefinition.Properties);
        var pipeline = context.CreateRenderPipeline(scroll.ShaderDefinition, compiler);
        try { Apply(scroll, pipeline.Parameters, textures, context); return pipeline; }
        catch { pipeline.Dispose(); throw; }
    }

    /// <summary>Atomically replaces a matching parameter collection. Failed decoding/binding leaves it unchanged.</summary>
    public static void Apply(ResolvedScroll scroll, ForgeParameters destination, Func<string, ShaderPropertyDefinition, ForgeTexture> textures, ForgeContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(scroll); ArgumentNullException.ThrowIfNull(destination); ArgumentNullException.ThrowIfNull(textures);
        using var pending = new ForgeParameters(scroll.ShaderDefinition.Properties);
        foreach (var (name, parameter) in scroll.EffectiveParameters)
        {
            switch (parameter.Value)
            {
                case float number: pending.SetFloat(name, number); break;
                case int number: pending.SetInt(name, number); break;
                case uint number: pending.SetUInt(name, number); break;
                case bool boolean: pending.SetBool(name, boolean); break;
                case FVector2 vector: pending.SetVector(name, vector); break;
                case FVector3 vector: pending.SetVector(name, vector); break;
                case FVector4 vector: pending.SetVector(name, vector); break;
                case FMatrix2x2 matrix: pending.SetMatrix(name, matrix); break;
                case FMatrix3x3 matrix: pending.SetMatrix(name, matrix); break;
                case FMatrix4x4 matrix: pending.SetMatrix(name, matrix); break;
                case string reference:
                    if (ScrollResolver.IsDefaultTextureReference(reference))
                    {
                        if (context is null) throw new ArgumentException("A Forge context is required for default texture bindings.");
                        using var texture = context.GetDefaultTexture(reference.Length == 0 ? "white" : reference);
                        pending.SetTexture(name, texture);
                    }
                    else pending.SetTexture(name, textures(reference, parameter.Property) ?? throw new InvalidOperationException($"Texture resolver returned null for '{reference}'."));
                    break;
                default: throw new NotSupportedException($"Forge does not support Scroll property '{name}' of type {parameter.Property.Type}.");
            }
        }
        destination.CopyFrom(pending);
    }
}

