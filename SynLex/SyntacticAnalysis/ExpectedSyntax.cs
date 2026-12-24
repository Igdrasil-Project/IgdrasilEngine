using System.Collections.Generic;

namespace SynLex.SyntacticAnalysis;

public sealed record SyntaxExpectation(int Offset, string? Literal, int? TokenKind, string Context);
public sealed record MissingSyntax(int Offset, string? Literal, int? TokenKind);

/// <summary>Sidecar recovery information; does not change positional AST child indices.</summary>
public sealed class SyntaxRecovery
{
    private readonly List<SyntaxExpectation> _expected = [];
    private readonly List<MissingSyntax> _missing = [];
    public IReadOnlyList<SyntaxExpectation> Expected => _expected.AsReadOnly();
    public IReadOnlyList<MissingSyntax> Missing => _missing.AsReadOnly();
    public void Expect(int offset, string? literal, int? kind, string context)
    {
        var item = new SyntaxExpectation(offset, literal, kind, context);
        if (!_expected.Contains(item)) _expected.Add(item);
    }
    public void MissingToken(int offset, string? literal, int? kind) => _missing.Add(new(offset, literal, kind));
}
