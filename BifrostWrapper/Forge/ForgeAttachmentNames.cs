using System.Text.RegularExpressions;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Target-local, case-sensitive attachment names, independent of material semantics.</summary>
public static class ForgeAttachmentNames
{
    /// <summary>Validates an optional complete ordered name list.</summary>
    public static void Validate(IReadOnlyList<string> names, int count)
    {
        if (names.Count == 0) return;
        if (names.Count != count || names.Distinct(StringComparer.Ordinal).Count() != count || names.Any(name => name is null || !Regex.IsMatch(name,@"^[A-Za-z_][A-Za-z_0-9]*$")))
            throw new ArgumentException("ColorNames must contain one unique identifier per color attachment.");
    }
    /// <summary>Resolves a name or decimal output location. Returns false for an absent name or out-of-range index.</summary>
    public static bool TryResolve(IReadOnlyList<string> names, int count, string reference, out uint index)
    {
        if (uint.TryParse(reference,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out index)) return index < count;
        for (var i = 0; i < names.Count; i++) if (names[i] == reference) { index = (uint)i; return true; }
        index = 0; return false;
    }
}
