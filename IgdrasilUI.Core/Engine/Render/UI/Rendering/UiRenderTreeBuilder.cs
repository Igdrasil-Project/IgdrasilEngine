using System.Globalization;
using IgdrasilEngine.Engine.Mathematics.Vectors;
using IgdrasilEngine.Engine.Render.UI.Documents;
using IgdrasilEngine.Engine.Render.UI.Documents.Elements;
using IgdrasilEngine.Engine.Render.UI.Layout;
using IgdrasilEngine.Engine.Render.UI.Runtime;
using IgdrasilEngine.Engine.Render.UI.Styles;

namespace IgdrasilEngine.Engine.Render.UI.Rendering;

public sealed class UiRenderTreeBuilder
{
    public IReadOnlyList<IUiRenderCommand> Build(UiRuntime runtime, int width, int height, bool pixelSnap)
    {
        var commands = new List<IUiRenderCommand>();
        var root = new UiRect(0, 0, width, height);
        Layout(runtime, runtime.Document, root, pixelSnap);
        Emit(runtime, runtime.Document, commands);
        return commands;
    }

    private static void Layout(UiRuntime runtime, Element element, UiRect rect, bool pixelSnap)
    {
        if (pixelSnap)
            rect = new UiRect(MathF.Round(rect.X), MathF.Round(rect.Y), MathF.Round(rect.Width), MathF.Round(rect.Height));

        runtime.Layout.SetBox(element, rect);

        if (element is not ContainerElement container || container.Children.Count == 0)
            return;

        var style = runtime.Styles.Get(element);
        var padding = ReadFloat(style, StyleProperty.Padding, 0);
        var gap = ReadFloat(style, StyleProperty.Gap, 0);
        var x = rect.X + padding;
        var y = rect.Y + padding;
        var innerWidth = MathF.Max(0, rect.Width - padding * 2);
        var innerHeight = MathF.Max(0, rect.Height - padding * 2);

        foreach (var child in container.Children)
        {
            var childStyle = runtime.Styles.Get(child);
            if (!IsDisplayed(child, childStyle))
            {
                runtime.Layout.SetBox(child, UiRect.Empty);
                continue;
            }

            var defaultHeight = child switch
            {
                TextElement => ReadFloat(childStyle, StyleProperty.FontSize, 16) * 1.25f,
                ContainerElement nested => nested.Children.Count * 24f,
                _ => 0
            };
            var childHeight = MathF.Max(0, ReadFloat(childStyle, StyleProperty.Height, defaultHeight, innerHeight));
            var childWidth = MathF.Max(0, ReadFloat(childStyle, StyleProperty.Width, innerWidth, innerWidth));
            var position = ReadString(childStyle, StyleProperty.Position)?
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (position is { Length: 2 })
            {
                var offsetX = ParseFloat(position[0], float.NaN, innerWidth);
                var offsetY = ParseFloat(position[1], float.NaN, innerHeight);
                if (float.IsFinite(offsetX) && float.IsFinite(offsetY))
                {
                    Layout(runtime, child, new UiRect(x + offsetX, rect.Y + padding + offsetY, childWidth, childHeight), pixelSnap);
                    continue;
                }
            }

            Layout(runtime, child, new UiRect(x, y, childWidth, childHeight), pixelSnap);
            y += childHeight + gap;
        }
    }

    private static bool IsDisplayed(Element element, ComputedStyle style) =>
        element.GetAttribute("hidden") is null &&
        !string.Equals(ReadString(style, StyleProperty.Display)?.Trim(), "none", StringComparison.OrdinalIgnoreCase);

    private static void Emit(UiRuntime runtime, Element element, List<IUiRenderCommand> commands)
    {
        var style = runtime.Styles.Get(element);
        if (!IsDisplayed(element, style)) return;
        var rect = runtime.Layout.GetBox(element);
        var opacity = ReadFloat(style, StyleProperty.Opacity, 1);

        if (TryReadColor(style, StyleProperty.BackgroundColor, out var background) && background.W > 0)
            commands.Add(new UiDrawRectCommand(element, rect, background, opacity));

        switch (element)
        {
            case TextElement text:
                commands.Add(new UiDrawTextCommand(
                    element,
                    rect,
                    text.Text,
                    ReadString(style, StyleProperty.FontFamily),
                    ReadFloat(style, StyleProperty.FontSize, 16),
                    TryReadColor(style, StyleProperty.Color, out var color) ? color : UiColors.White,
                    opacity,
                    ReadEnum<TextAlignment>(style, StyleProperty.TextAlign)
                ));
                break;
            case ImageElement { Source: { Length: > 0 } source }:
                commands.Add(new UiDrawImageCommand(element, rect, source, opacity));
                break;
        }

        if (element is not ContainerElement container) return;
        foreach (var child in container.Children)
            Emit(runtime, child, commands);
    }

    private static string? ReadString(ComputedStyle style, StyleProperty property) =>
        style.TryGetValue(property, out var value) ? value?.ToString() : null;
    private static TEnum? ReadEnum<TEnum>(ComputedStyle style, StyleProperty property) where TEnum : struct =>
        style.TryGetValue(property, out var value) 
        && Enum.TryParse<TEnum>(value?.ToString(), true, out var e) ? e : null;

    private static float ReadFloat(ComputedStyle style, StyleProperty property, float fallback, float? reference = null)
    {
        if (!style.TryGetValue(property, out var value) || value == null)
            return fallback;

        return value switch
        {
            float f => f,
            double d => (float)d,
            int i => i,
            string s => ParseFloat(s, fallback, reference),
            _ => fallback
        };
    }

    private static float ParseFloat(string value, float fallback, float? reference = null)
    {
        value = value.Trim();
        var scale = 1f;
        if (value.EndsWith('%'))
        {
            if (reference is null) return fallback;
            scale = reference.Value * .01f;
            value = value[..^1];
        }
        else if (value.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            value = value[..^2];
        }

        return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && float.IsFinite(result * scale)
            ? result * scale
            : fallback;
    }

    private static bool TryReadColor(ComputedStyle style, StyleProperty property, out FVector4 color)
    {
        color = UiColors.Transparent;
        if (!style.TryGetValue(property, out var value) || value == null)
            return false;

        switch (value)
        {
            case FVector4 vector:
                color = vector;
                return true;
            case string text:
                return TryParseColor(text, out color);
            default:
                return false;
        }
    }

    private static bool TryParseColor(string value, out FVector4 color)
    {
        value = value.Trim();
        color = value.ToLowerInvariant() switch
        {
            "transparent" => UiColors.Transparent,
            "white" => UiColors.White,
            "black" => UiColors.Black,
            "red" => UiColors.Red,
            "green" => UiColors.Green,
            "blue" => UiColors.Blue,
            "gray" or "grey" => UiColors.Gray,
            "yellow" => UiColors.Yellow,
            "cyan" => UiColors.Cyan,
            "magenta" => UiColors.Magenta,
            _ => UiColors.Transparent
        };

        if (color.W > 0 || value.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            return true;

        if (value.Length is not 7 and not 9 || value[0] != '#')
            return false;

        if (!int.TryParse(value[1..3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ri) ||
            !int.TryParse(value[3..5], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var gi) ||
            !int.TryParse(value[5..7], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bi))
            return false;

        var ai = 255;
        if (value.Length == 9 &&
            !int.TryParse(value[7..9], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ai))
            return false;

        var r = ri / 255f;
        var g = gi / 255f;
        var b = bi / 255f;
        var a = ai / 255f;
        color = new FVector4(r, g, b, a);
        return true;
    }
}
