using IgdrasilEngine.RuneTooling.Core.Lexer;
using SynLex;
using SynLex.SyntacticAnalysis;
using Kind = IgdrasilEngine.RuneTooling.Core.Lexer.RuneLexer.Kind;

namespace IgdrasilEngine.RuneTooling.Core.Syntax;

public enum RuneSyntaxKind
{
    Document = 1000, Shader, Module, Abstract, Extends, Import,
    Requires, Implements, Dispatch, Properties, InstanceProperties,
    Bindings, RenderTarget, Pass, Property, Attribute, Binding,
    Stage, Directive, InheritanceOperation, Value, Group, Token, Error, StageBlock
}

public sealed record RuneParseDiagnostic(string Code, string Message, int Offset, int Length);
public sealed record RuneParseResult(AbstractSyntaxTree Ast, IReadOnlyList<RuneParseDiagnostic> Diagnostics)
{
    public bool IsSuccess => Diagnostics.Count == 0;
    public SyntaxRecovery Recovery { get; init; } = new();
}

/// <summary>Syntax only. Does not load imports or resolve contracts.</summary>
public sealed class RuneParser
{
    private readonly TokenCursor _cursor;
    private readonly List<RuneParseDiagnostic> _diagnostics = [];
    private readonly string _text;
    private Token _last;
    private readonly SyntaxRecovery _recovery = new();

    private RuneParser(string text, IReadOnlyList<Token> tokens)
    {
        _text = text;
        _cursor = new TokenCursor(tokens);
    }

    public static RuneParseResult Parse(RuneSourceText source)
    {
        var lexical = RuneLexer.Tokenize(source);
        var parser = new RuneParser(source.Text, (lexical.Tokens ?? new List<Token>())
            .Where(t => t.Type != (int)Kind.Comment && t.Type != (int)Kind.Whitespace).ToArray());
        foreach (var diagnostic in lexical.Diagnostics)
            parser._diagnostics.Add(new RuneParseDiagnostic(diagnostic.Code, diagnostic.Message, diagnostic.Offset, diagnostic.Length));
        foreach (var token in lexical.Tokens ?? new List<Token>())
        {
            var code = (Kind)token.Type switch
            {
                Kind.UnclosedSource => "RUNE1001",
                Kind.UnclosedComment => "RUNE1002",
                Kind.UnclosedString => "RUNE1003",
                _ => null
            };
            if (code != null) parser._diagnostics.Add(new RuneParseDiagnostic(code, "Unclosed lexical construct.", token.Offset, token.Length));
        }
        return new RuneParseResult(parser.Document(), parser._diagnostics.AsReadOnly()) { Recovery = parser._recovery };
    }

    private Token? Current => _cursor.Peek();
    private bool Is(string value) => Current?.Content == value;
    private Token Read() => _last = _cursor.Read();
    private AbstractSyntaxTree Leaf() => new(Read());
    private int Offset => Current?.Offset ?? _text.Length;

    private void Error(string message) => _diagnostics.Add(new RuneParseDiagnostic("RUNE2001", message, Offset, Current?.Length ?? 0));

    private AbstractSyntaxTree Node(RuneSyntaxKind kind, int start, List<AbstractSyntaxTree> children)
    {
        var end = Math.Clamp(_last.EndOffset, start, _text.Length);
        var position = children.Count > 0 ? children[0].Token.Position : new TextPosition(0, 0);
        return new AbstractSyntaxTree(new Token(_text[start..end], (int)kind, position) { Offset = start, Length = end - start }, children.ToArray());
    }

    private void Expect(string value, List<AbstractSyntaxTree> children)
    {
        _recovery.Expect(Offset, value, null, "literal");
        if (Is(value)) children.Add(Leaf());
        else { _recovery.MissingToken(Offset, value, null); Error($"Expected '{value}'."); }
    }

    private void ExpectKind(Kind kind, List<AbstractSyntaxTree> children)
    {
        _recovery.Expect(Offset, null, (int)kind, "token");
        if (Current?.Type == (int)kind) children.Add(Leaf());
        else { _recovery.MissingToken(Offset, null, (int)kind); Error($"Expected {kind}."); }
    }

    private AbstractSyntaxTree Document()
    {
        var children = new List<AbstractSyntaxTree>();
        var start = 0;
        foreach (var keyword in new[] { "Abstract", "Shader", "Module" }) _recovery.Expect(Offset, keyword, null, "document");
        var abstractShader = Is("Abstract");
        if (abstractShader) children.Add(Leaf());
        var module = Is("Module");
        if (!module && !Is("Shader")) Error("Expected Shader or Module declaration.");
        else
        {
            var declaration = new List<AbstractSyntaxTree> { Leaf() };
            ExpectKind(Kind.String, declaration);
            if (Is("Extends")) declaration.Add(Contract(RuneSyntaxKind.Extends));
            if (abstractShader && module) Error("Module cannot be abstract.");
            Block(declaration, module ? RuneSyntaxKind.Module : RuneSyntaxKind.Shader);
            children.Add(Node(module ? RuneSyntaxKind.Module : RuneSyntaxKind.Shader, start, declaration));
        }
        while (!_cursor.AtEnd)
        {
            Error("Unexpected trailing token.");
            children.Add(Leaf());
        }
        return Node(RuneSyntaxKind.Document, start, children);
    }

    private void Block(List<AbstractSyntaxTree> children, RuneSyntaxKind owner)
    {
        if (!Is("{")) { Expect("{", children); return; }
        children.Add(Leaf());
        while (!_cursor.AtEnd && !Is("}"))
        {
            var before = _cursor.Position;
            RecordDeclarations(owner);
            children.Add(Declaration(owner));
            if (_cursor.Position == before) { Error("Unexpected token."); children.Add(Leaf()); }
        }
        RecordDeclarations(owner);
        Expect("}", children);
    }

    private void RecordDeclarations(RuneSyntaxKind owner)
    {
        string[] keywords = owner switch
        {
            RuneSyntaxKind.StageBlock => ["Import", "Source"],
            RuneSyntaxKind.Module or RuneSyntaxKind.Shader => ["Import", "Requires", "Implements", "Dispatch", "Properties", "InstanceProperties", "Bindings", "RenderTarget", "Pass", "Source", "Add", "Override", "Replace", "Remove", "Extend"],
            _ => []
        };
        foreach (var keyword in keywords) _recovery.Expect(Offset, keyword, null, owner.ToString());
        if (owner is RuneSyntaxKind.Module or RuneSyntaxKind.Pass)
            foreach (var stage in new[] { "Vertex", "Fragment", "Geometry", "Compute" }) _recovery.Expect(Offset, stage, null, owner.ToString());
    }

    private AbstractSyntaxTree Declaration(RuneSyntaxKind owner)
    {
        if (owner is RuneSyntaxKind.Properties or RuneSyntaxKind.InstanceProperties)
            return Is("[") ? Attribute() : Property();
        if (owner == RuneSyntaxKind.Bindings) return Line(RuneSyntaxKind.Binding);
        if (owner == RuneSyntaxKind.Directive)
            return _cursor.Peek(1)?.Content == "{" ? Section(RuneSyntaxKind.Directive, false) : Line(RuneSyntaxKind.Directive);
        if (owner == RuneSyntaxKind.StageBlock)
        {
            if (Is("Import")) return Contract(RuneSyntaxKind.Import);
            if (Is("Source")) return Stage();
            Error("Expected Import or Source in stage block.");
            return Line(RuneSyntaxKind.Error);
        }
        if (owner == RuneSyntaxKind.Pass && IsStageName(Current?.Content)) return StageDeclaration();
        if (owner == RuneSyntaxKind.Module && IsStageName(Current?.Content)) return StageDeclaration();
        if (owner is RuneSyntaxKind.Pass or RuneSyntaxKind.RenderTarget)
        {
            if (owner == RuneSyntaxKind.Pass && Is("Stencil") && _cursor.Peek(1)?.Content == "{")
                return Section(RuneSyntaxKind.Directive, false);
            return Line(RuneSyntaxKind.Directive);
        }
        var keyword = Current?.Content;
        switch (keyword)
        {
            case "Import": return Contract(RuneSyntaxKind.Import);
            case "Requires": return Contract(RuneSyntaxKind.Requires);
            case "Implements": return Contract(RuneSyntaxKind.Implements);
            case "Dispatch": return Contract(RuneSyntaxKind.Dispatch);
            case "Properties": return Section(RuneSyntaxKind.Properties, false);
            case "InstanceProperties": return Section(RuneSyntaxKind.InstanceProperties, false);
            case "Bindings": return Section(RuneSyntaxKind.Bindings, false);
            case "RenderTarget": return Section(RuneSyntaxKind.RenderTarget, true);
            case "Pass": return Section(RuneSyntaxKind.Pass, false, true);
            case "Source": return Stage();
            case "Add": case "Override": case "Replace": case "Remove": case "Extend":
                return InheritanceOperation();
            default:
                Error($"Unexpected declaration '{keyword}'.");
                return Line(RuneSyntaxKind.Error);
        }
    }

    private AbstractSyntaxTree InheritanceOperation()
    {
        var start = Offset;
        var children = new List<AbstractSyntaxTree> { Leaf() };
        if (Current?.Content is "Property" or "Binding" or "RenderTarget" or "Pass")
            children.Add(Leaf());
        else Error("Expected inheritance component kind.");
        ExpectKind(Kind.String, children);
        return Node(RuneSyntaxKind.InheritanceOperation, start, children);
    }

    private AbstractSyntaxTree Section(RuneSyntaxKind kind, bool named, bool optionalName = false)
    {
        var start = Offset;
        var children = new List<AbstractSyntaxTree> { Leaf() };
        if (named || optionalName && Current?.Type == (int)Kind.String) ExpectKind(Kind.String, children);
        Block(children, kind);
        return Node(kind, start, children);
    }

    private AbstractSyntaxTree Contract(RuneSyntaxKind kind)
    {
        var start = Offset;
        var children = new List<AbstractSyntaxTree> { Leaf() };
        ExpectKind(Kind.String, children);
        if (kind == RuneSyntaxKind.Requires) { Expect("As", children); ExpectKind(Kind.String, children); }
        if (kind == RuneSyntaxKind.Implements)
        {
            Expect("With", children); ExpectKind(Kind.String, children);
            if (Is("At")) { children.Add(Leaf()); ExpectKind(Kind.Number, children); }
        }
        if (kind == RuneSyntaxKind.Dispatch)
        {
            foreach (var keyword in new[] { "Takes", "Returns", "Calls" })
            { Expect(keyword, children); ExpectKind(Kind.String, children); }
        }
        return Node(kind, start, children);
    }

    private static bool IsStageName(string? name) => name is "Vertex" or "Fragment" or "Geometry" or "Compute";

    private AbstractSyntaxTree StageDeclaration() => _cursor.Peek(1)?.Content == "{"
        ? Section(RuneSyntaxKind.StageBlock, false) : Stage();

    private AbstractSyntaxTree Stage()
    {
        var start = Offset;
        var children = new List<AbstractSyntaxTree> { Leaf() };
        Expect("=", children);
        if (Current?.Type is (int)Kind.EmbeddedSource or (int)Kind.UnclosedSource or (int)Kind.String)
            children.Add(Leaf());
        else Error("Expected embedded source or source path.");
        return Node(RuneSyntaxKind.Stage, start, children);
    }

    private AbstractSyntaxTree Property()
    {
        var start = Offset;
        var children = new List<AbstractSyntaxTree>();
        ExpectKind(Kind.Identifier, children);
        ExpectKind(Kind.Identifier, children);
        if (Current?.Type == (int)Kind.String) children.Add(Leaf());
        Expect("=", children);
        if (Current?.Content is "(" or "[") children.Add(Group());
        else
        {
            if (Is("-") || Is("+")) children.Add(Leaf());
            if (Current?.Type is (int)Kind.Number or (int)Kind.String or (int)Kind.Identifier) children.Add(Leaf());
            else Error("Expected property value.");
        }
        return Node(RuneSyntaxKind.Property, start, children);
    }

    private AbstractSyntaxTree Attribute()
    {
        var start = Offset;
        return Node(RuneSyntaxKind.Attribute, start, new List<AbstractSyntaxTree> { Group() });
    }

    private AbstractSyntaxTree Group(int depth = 0)
    {
        var start = Offset;
        var close = Is("(") ? ")" : "]";
        var children = new List<AbstractSyntaxTree> { Leaf() };
        while (!_cursor.AtEnd && !Is(close) && !Is("}") && !Is("{") && !Is(")") && !Is("]"))
        {
            if (Is("(") || Is("["))
            {
                if (depth >= 128) { Error("Group nesting limit exceeded."); break; }
                children.Add(Group(depth + 1));
            }
            else children.Add(Leaf());
        }
        Expect(close, children);
        return Node(RuneSyntaxKind.Group, start, children);
    }

    // Legacy directives have variable arity; preserve their tokens for a later grammar/lowering pass.
    private AbstractSyntaxTree Line(RuneSyntaxKind kind)
    {
        var start = Offset;
        var line = Current?.Position.Line;
        var children = new List<AbstractSyntaxTree>();
        while (!_cursor.AtEnd && !Is("}") && !Is("{") && Current?.Position.Line == line)
            children.Add(Is("(") || Is("[") ? Group() : Leaf());
        return Node(kind, start, children);
    }
}
