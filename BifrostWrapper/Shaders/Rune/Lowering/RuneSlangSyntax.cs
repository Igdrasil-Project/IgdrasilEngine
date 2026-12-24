namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;

internal static class RuneSlangSyntax
{
    private static readonly HashSet<string> ExpressionKeywords = new(StringComparer.Ordinal)
    {
        "return", "if", "else", "for", "while", "do", "switch", "case", "default", "break", "continue",
        "discard", "struct", "interface", "class", "typedef", "cbuffer", "tbuffer", "namespace", "template",
        "public", "private", "protected", "static", "const", "in", "out", "inout", "uniform", "extern",
        "shared", "groupshared", "volatile", "register", "precision", "inline", "true", "false", "null",
        "nullptr", "this", "base", "new", "delete", "sizeof", "typeid", "operator", "as", "is", "throw",
        "try", "catch", "finally", "goto", "let", "var", "auto", "override", "mutable"
    };

    private static readonly HashSet<string> AssignmentOperators = new(StringComparer.Ordinal)
    {
        "=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", "++", "--"
    };

    internal static bool IsMemberOrNamespaceAccess(IReadOnlyList<RuneSlangToken> tokens, int index) =>
        index > 0 && tokens[index - 1].Text is "." or "->" or "::";

    internal static bool LooksLikeDeclarationName(IReadOnlyList<RuneSlangToken> tokens, int index)
    {
        if (index == 0) return false;
        var previous = tokens[index - 1];
        if (previous.Kind != RuneSlangTokenKind.Identifier) return false;
        return !ExpressionKeywords.Contains(previous.Text);
    }

    internal static List<RunePostfixOperation> ParsePostfixChain(IReadOnlyList<RuneSlangToken> tokens, int startIndex, out int lastTokenIndex)
    {
        var operations = new List<RunePostfixOperation>();
        var index = startIndex;
        lastTokenIndex = startIndex - 1;
        while (index < tokens.Count)
        {
            if (tokens[index].Text == "." && index + 1 < tokens.Count && tokens[index + 1].Kind == RuneSlangTokenKind.Identifier)
            {
                operations.Add(new(false, tokens[index + 1].Text, 0, 0));
                lastTokenIndex = index + 1;
                index += 2;
                continue;
            }
            if (tokens[index].Text == "[")
            {
                var matching = FindMatching(tokens, index, "[", "]");
                if (matching < 0) break;
                operations.Add(new(true, string.Empty, tokens[index].End, tokens[matching].Start));
                lastTokenIndex = matching;
                index = matching + 1;
                continue;
            }
            break;
        }
        return operations;
    }

    internal static int FindMatching(IReadOnlyList<RuneSlangToken> tokens, int openIndex, string open, string close)
    {
        var depth = 0;
        for (var index = openIndex; index < tokens.Count; index++)
        {
            if (tokens[index].Text == open) depth++;
            else if (tokens[index].Text == close && --depth == 0) return index;
        }
        return -1;
    }

    internal static bool TryParseIntegerLiteral(string text, out int value)
    {
        value = 0;
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return false;
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            var digits = trimmed[2..].TrimEnd('u', 'U', 'l', 'L');
            return digits.Length != 0 && int.TryParse(digits, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 0;
        }
        var decimalText = trimmed.TrimEnd('u', 'U');
        if (decimalText.Length == 0 || decimalText.IndexOfAny(['.', 'e', 'E', 'x', 'X']) >= 0) return false;
        return int.TryParse(decimalText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 0;
    }

    internal static bool TryParseIndexLiteral(string text, out int value)
    {
        value = 0;
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed.IndexOfAny(['.', 'e', 'E', 'x', 'X', '+', '-']) >= 0) return false;
        var digits = trimmed.TrimEnd('u', 'U');
        return digits.Length != 0 && digits.All(char.IsDigit) && TryParseIntegerLiteral(trimmed, out value);
    }

    internal static bool TryNormalizeSwizzle(string text, int width, out string normalized)
    {
        normalized = string.Empty;
        if (text.Length is 0 or > 4) return false;
        Span<char> result = stackalloc char[text.Length];
        for (var index = 0; index < text.Length; index++)
        {
            var mapped = text[index] switch
            {
                'x' or 'r' or 's' => 'x',
                'y' or 'g' or 't' => 'y',
                'z' or 'b' or 'p' => 'z',
                'w' or 'a' or 'q' => 'w',
                _ => '\0'
            };
            if (mapped == '\0') return false;
            var component = mapped switch { 'x' => 0, 'y' => 1, 'z' => 2, _ => 3 };
            if (component >= width) return false;
            result[index] = mapped;
        }
        normalized = new string(result);
        return true;
    }

    internal static string ComponentName(int component) => component switch
    {
        0 => "x",
        1 => "y",
        2 => "z",
        _ => "w"
    };

    internal static bool IsLValueContext(IReadOnlyList<RuneSlangToken> tokens, int startIndex, int lastTokenIndex)
    {
        if (startIndex > 0 && tokens[startIndex - 1].Text is "++" or "--" or "&" or "out" or "inout") return true;
        if (lastTokenIndex + 1 < tokens.Count && AssignmentOperators.Contains(tokens[lastTokenIndex + 1].Text)) return true;
        return false;
    }

    internal static bool TryReadQualifiedName(IReadOnlyList<RuneSlangToken> tokens, int startIndex, out List<string> parts, out int lastTokenIndex)
    {
        parts = [];
        if (startIndex >= tokens.Count || tokens[startIndex].Kind != RuneSlangTokenKind.Identifier)
        {
            lastTokenIndex = startIndex;
            return false;
        }
        parts.Add(tokens[startIndex].Text);
        var index = startIndex + 1;
        while (index + 1 < tokens.Count && tokens[index].Text == "::" && tokens[index + 1].Kind == RuneSlangTokenKind.Identifier)
        {
            parts.Add(tokens[index + 1].Text);
            index += 2;
        }
        lastTokenIndex = index - 1;
        return true;
    }

    internal static string QualifierOf(List<string> qualifiedParts)
    {
        if (qualifiedParts.Count <= 1) return string.Empty;
        return string.Join("::", qualifiedParts.Take(qualifiedParts.Count - 1)) + "::";
    }

    internal static bool IsBuiltinTypeName(string name) => name is
        "bool" or "int" or "uint" or "float" or "double" or "half" or "min16float" or
        "int2" or "int3" or "int4" or "uint2" or "uint3" or "uint4" or "bool2" or "bool3" or "bool4" or
        "float2" or "float3" or "float4" or "half2" or "half3" or "half4" or
        "float2x2" or "float3x3" or "float4x4" or "int2x2" or "int3x3" or "int4x4" or
        "uint2x2" or "uint3x3" or "uint4x4";

    internal static bool IsZeroEffectCallName(string name) => name is
        "uint" or "int" or "float" or "bool" or "asuint" or "asint" or "asfloat" or "min" or "max" or "clamp" or "abs" or "length";
}
