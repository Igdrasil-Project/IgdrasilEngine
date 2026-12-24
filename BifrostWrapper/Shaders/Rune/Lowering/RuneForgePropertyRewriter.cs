using System.Text;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;

/// <summary>
/// Rewrites numeric Rune material property reads into direct reads from the Forge parameter buffer,
/// keeping the existing materialisation path only for references that cannot be lowered directly.
/// </summary>
internal sealed class RuneForgePropertyRewriter
{
    private static readonly Regex IdentifierPattern = new(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.CultureInvariant);

    private readonly Dictionary<string, ForgeNumericProperty> _symbols = new(StringComparer.Ordinal);
    private readonly HashSet<string> _directUsed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _fallback = new(StringComparer.Ordinal);

    internal RuneForgePropertyRewriter(ForgeParameterLayout layout, IReadOnlyList<ShaderBindingDefinition> bindings)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(bindings);
        foreach (var property in layout.Properties)
        {
            if (layout.TryGetNumericProperty(property.Name, out var numeric))
                _symbols[property.Name] = numeric;
        }
        foreach (var binding in bindings)
        {
            if (binding.SourceKind != ShaderBindingSourceKind.Property || binding.Transpose) continue;
            if (!layout.TryGetNumericProperty(binding.SourceName, out var source)) continue;
            if (binding.TargetName == binding.SourceName) continue;
            _symbols.TryAdd(binding.TargetName, source);
        }
    }

    /// <summary>True when the property still needs the generated static materialisation declaration.</summary>
    internal bool RequiresMaterialization(string propertyName) =>
        _fallback.Contains(propertyName) || !_directUsed.Contains(propertyName);

    /// <summary>Rewrites all supported reads in one Slang module or stage fragment.</summary>
    internal string Rewrite(string source)
    {
        if (string.IsNullOrEmpty(source) || _symbols.Count == 0) return source;
        return RewriteWithState(source, new RewriteState());
    }

    private string RewriteWithState(string source, RewriteState state)
    {
        var tokens = RuneSlangLexer.Tokenize(source);
        if (tokens.Count == 0) return source;
        var edits = new List<TextEdit>();
        var bracketDepth = 0;
        var inDeclaration = false;
        var declarationFrames = 0;
        var declarationBracketDepth = 0;
        var expectingDeclarator = false;

        for (var index = 0; index < tokens.Count;)
        {
            var token = tokens[index];
            if (token.Text == "[") bracketDepth++;
            else if (token.Text == "]") bracketDepth = Math.Max(0, bracketDepth - 1);
            if (inDeclaration && (state.FrameCount < declarationFrames || bracketDepth < declarationBracketDepth ||
                token.Text == ";" || token.Text == "}"))
                inDeclaration = false;
            if (token.Kind == RuneSlangTokenKind.Directive)
            {
                ScanDirective(token.Text);
                index++;
                continue;
            }
            if (token.Text == ",")
            {
                if (inDeclaration && state.FrameCount == declarationFrames && bracketDepth == declarationBracketDepth)
                    expectingDeclarator = true;
                index++;
                continue;
            }
            if (token.Text == "{")
            {
                state.PushBrace();
                index++;
                continue;
            }
            if (token.Text == "}")
            {
                state.PopScope();
                index++;
                continue;
            }
            if (token.Text == "(")
            {
                state.PushParen();
                index++;
                continue;
            }
            if (token.Text == ")")
            {
                state.PopParen(tokens, index);
                index++;
                continue;
            }
            if (token.Kind != RuneSlangTokenKind.Identifier)
            {
                index++;
                continue;
            }
            if (RuneSlangSyntax.IsMemberOrNamespaceAccess(tokens, index))
            {
                index++;
                continue;
            }
            if (expectingDeclarator && state.FrameCount == declarationFrames && bracketDepth == declarationBracketDepth)
            {
                if (_symbols.ContainsKey(token.Text)) state.DeclareLocal(token.Text);
                expectingDeclarator = false;
                index++;
                continue;
            }
            if (token.Text is "let" or "var" or "auto" && index + 1 < tokens.Count && tokens[index + 1].Kind == RuneSlangTokenKind.Identifier)
            {
                inDeclaration = true;
                declarationFrames = state.FrameCount;
                declarationBracketDepth = bracketDepth;
                if (_symbols.ContainsKey(tokens[index + 1].Text)) state.DeclareLocal(tokens[index + 1].Text);
                index++;
                continue;
            }
            if (RuneSlangSyntax.LooksLikeDeclarationName(tokens, index))
            {
                inDeclaration = true;
                declarationFrames = state.FrameCount;
                declarationBracketDepth = bracketDepth;
                expectingDeclarator = false;
                if (_symbols.ContainsKey(token.Text)) state.DeclareLocal(token.Text);
                index++;
                continue;
            }
            if (!_symbols.TryGetValue(token.Text, out var property))
            {
                index++;
                continue;
            }
            if (state.IsLocal(token.Text))
            {
                index++;
                continue;
            }
            if (index + 1 < tokens.Count && tokens[index + 1].Text == "(")
            {
                _fallback.Add(property.Name);
                index++;
                continue;
            }
            var operations = RuneSlangSyntax.ParsePostfixChain(tokens, index + 1, out var lastOperationToken);
            var chainEnd = lastOperationToken >= index ? lastOperationToken : index;
            var hasComments = source.AsSpan(token.Start, tokens[chainEnd].End - token.Start).IndexOf("//", StringComparison.Ordinal) >= 0
                || source.AsSpan(token.Start, tokens[chainEnd].End - token.Start).IndexOf("/*", StringComparison.Ordinal) >= 0;
            if (!RuneSlangSyntax.IsLValueContext(tokens, index, chainEnd) && !hasComments &&
                TryBuildDirectExpression(property, operations, source, state, out var expression))
            {
                edits.Add(new(token.Start, tokens[chainEnd].End, expression));
                _directUsed.Add(property.Name);
                index = chainEnd + 1;
                continue;
            }
            _fallback.Add(property.Name);
            if (operations.Any(operation => operation.IsIndex))
            {
                var rebuilt = RebuildSpan(source, token.Start, tokens[chainEnd].End, operations, state);
                if (!string.Equals(rebuilt, source[token.Start..tokens[chainEnd].End], StringComparison.Ordinal))
                    edits.Add(new(token.Start, tokens[chainEnd].End, rebuilt));
            }
            index = chainEnd + 1;
        }
        return ApplyEdits(source, edits);
    }

    private bool TryBuildDirectExpression(
        ForgeNumericProperty property,
        List<RunePostfixOperation> operations,
        string source,
        RewriteState state,
        out string expression)
    {
        expression = string.Empty;
        if (property.IsScalar)
        {
            if (operations.Count == 0)
            {
                expression = ForgeParameterLayout.ToSlangPropertyValue(property.Type, property.Slot);
                return true;
            }
            if (property.Type == ShaderPropertyType.Float && operations.Count == 1 && !operations[0].IsIndex &&
                RuneSlangSyntax.TryNormalizeSwizzle(operations[0].Member, 1, out var scalarSwizzle) && scalarSwizzle == "x")
            {
                expression = ForgeParameterLayout.ToSlangPropertyValue(property.Type, property.Slot);
                return true;
            }
            return false;
        }
        if (property.IsVector)
        {
            var slotData = $"_RunePropertyData[{property.Slot}]";
            if (operations.Count == 0)
            {
                expression = ForgeParameterLayout.ToSlangPropertyValue(property.Type, property.Slot);
                return true;
            }
            var current = slotData;
            var width = property.ComponentCount;
            for (var operationIndex = 0; operationIndex < operations.Count; operationIndex++)
            {
                var operation = operations[operationIndex];
                if (!operation.IsIndex)
                {
                    if (!RuneSlangSyntax.TryNormalizeSwizzle(operation.Member, width, out var swizzle)) return false;
                    current = operationIndex == 0 ? $"{slotData}.{swizzle}" : $"{current}.{swizzle}";
                    width = swizzle.Length;
                    continue;
                }
                if (TryGetConstantIndex(operation, source, out var constant))
                {
                    if (constant >= width) return false;
                    current = operationIndex == 0
                        ? $"{slotData}.{RuneSlangSyntax.ComponentName(constant)}"
                        : $"{current}.{RuneSlangSyntax.ComponentName(constant)}";
                }
                else
                {
                    if (!TryRewriteIndex(operation, source, state, out var indexText)) return false;
                    if (operationIndex == 0 && width == 4) current = $"{slotData}[{indexText}]";
                    else if (operationIndex == 0)
                        current = width == 3 ? $"({slotData}.xyz)[{indexText}]" : $"({slotData}.xy)[{indexText}]";
                    else current = $"({current})[{indexText}]";
                }
                width = 1;
                if (operationIndex + 1 < operations.Count && operations[operationIndex + 1].IsIndex) return false;
            }
            expression = current;
            return true;
        }
        if (!property.IsMatrix) return false;
        var dimension = property.MatrixSize;
        if (operations.Count == 0)
        {
            expression = ForgeParameterLayout.ToSlangPropertyValue(property.Type, property.Slot);
            return true;
        }
        if (!operations[0].IsIndex) return false;
        string slotExpression;
        if (TryGetConstantIndex(operations[0], source, out var row))
        {
            if (row >= dimension) return false;
            slotExpression = (property.Slot + row).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        else
        {
            if (!TryRewriteIndex(operations[0], source, state, out var rowText)) return false;
            slotExpression = property.Slot == 0 ? rowText : $"{property.Slot} + ({rowText})";
        }
        var rawRow = $"_RunePropertyData[{slotExpression}]";
        if (operations.Count == 1)
        {
            expression = dimension switch
            {
                4 => rawRow,
                3 => rawRow + ".xyz",
                _ => rawRow + ".xy"
            };
            return true;
        }
        if (operations.Count != 2) return false;
        var second = operations[1];
        if (!second.IsIndex)
        {
            if (!RuneSlangSyntax.TryNormalizeSwizzle(second.Member, dimension, out var swizzle)) return false;
            expression = $"{rawRow}.{swizzle}";
            return true;
        }
        if (TryGetConstantIndex(second, source, out var column))
        {
            if (column >= dimension) return false;
            expression = $"{rawRow}.{RuneSlangSyntax.ComponentName(column)}";
            return true;
        }
        if (!TryRewriteIndex(second, source, state, out var columnText)) return false;
        expression = dimension switch
        {
            4 => $"{rawRow}[{columnText}]",
            3 => $"({rawRow}.xyz)[{columnText}]",
            _ => $"({rawRow}.xy)[{columnText}]"
        };
        return true;
    }

    private static bool TryGetConstantIndex(RunePostfixOperation operation, string source, out int value)
    {
        value = 0;
        var text = source[operation.InnerStart..operation.InnerEnd];
        if (text.Contains('\n') || text.Contains('\r')) return false;
        return RuneSlangSyntax.TryParseIndexLiteral(text, out value);
    }

    private bool TryRewriteIndex(RunePostfixOperation operation, string source, RewriteState state, out string text)
    {
        text = string.Empty;
        if (operation.InnerEnd <= operation.InnerStart) return false;
        var raw = source[operation.InnerStart..operation.InnerEnd];
        if (string.IsNullOrWhiteSpace(raw)) return false;
        text = RewriteWithState(raw, state.CreateFragmentState());
        return !string.IsNullOrWhiteSpace(text);
    }

    private string RebuildSpan(
        string source,
        int start,
        int end,
        List<RunePostfixOperation> operations,
        RewriteState state)
    {
        var builder = new StringBuilder(end - start);
        var cursor = start;
        foreach (var operation in operations)
        {
            if (!operation.IsIndex) continue;
            if (operation.InnerStart < cursor || operation.InnerEnd > end) continue;
            builder.Append(source, cursor, operation.InnerStart - cursor);
            var raw = source[operation.InnerStart..operation.InnerEnd];
            builder.Append(RewriteWithState(raw, state.CreateFragmentState()));
            cursor = operation.InnerEnd;
        }
        builder.Append(source, cursor, end - cursor);
        return builder.ToString();
    }

    private void ScanDirective(string directive)
    {
        if (directive.StartsWith("#line", StringComparison.OrdinalIgnoreCase)) return;
        foreach (Match match in IdentifierPattern.Matches(directive))
        {
            if (_symbols.TryGetValue(match.Value, out var property))
                _fallback.Add(property.Name);
        }
    }

    private static string ApplyEdits(string source, List<TextEdit> edits)
    {
        if (edits.Count == 0) return source;
        edits.Sort((left, right) => left.Start.CompareTo(right.Start));
        var builder = new StringBuilder(source.Length);
        var cursor = 0;
        foreach (var edit in edits)
        {
            if (edit.Start < cursor) continue;
            builder.Append(source, cursor, edit.Start - cursor);
            builder.Append(edit.Replacement);
            cursor = edit.End;
        }
        builder.Append(source, cursor, source.Length - cursor);
        return builder.ToString();
    }

    private readonly record struct TextEdit(int Start, int End, string Replacement);

    private sealed class ScopeFrame(bool isParen = false)
    {
        internal bool IsParen { get; } = isParen;
        internal HashSet<string> Names { get; } = new(StringComparer.Ordinal);
    }

    private sealed class RewriteState
    {
        private readonly List<ScopeFrame> _frames = [new()];
        private readonly List<string> _pending = [];

        internal int FrameCount => _frames.Count;

        internal bool IsLocal(string name)
        {
            for (var frame = _frames.Count - 1; frame >= 0; frame--)
                if (_frames[frame].Names.Contains(name)) return true;
            return false;
        }

        internal void DeclareLocal(string name) => _frames[^1].Names.Add(name);

        internal void PushBrace()
        {
            var frame = new ScopeFrame();
            foreach (var name in _pending) frame.Names.Add(name);
            _pending.Clear();
            _frames.Add(frame);
        }

        internal void PopScope()
        {
            if (_frames.Count > 1) _frames.RemoveAt(_frames.Count - 1);
        }

        internal void PushParen() => _frames.Add(new ScopeFrame(true));

        internal void PopParen(IReadOnlyList<RuneSlangToken> tokens, int closeIndex)
        {
            if (_frames.Count <= 1 || !_frames[^1].IsParen) return;
            var closed = _frames[^1];
            _frames.RemoveAt(_frames.Count - 1);
            if (closed.Names.Count == 0) return;
            var next = closeIndex + 1;
            while (next < tokens.Count && tokens[next].Kind == RuneSlangTokenKind.Directive) next++;
            var functionSignature = next < tokens.Count &&
                (tokens[next].Text == "{" || tokens[next].Text == ":" || tokens[next].Text == "const" || tokens[next].Text == "override");
            if (functionSignature)
            {
                _pending.AddRange(closed.Names);
                return;
            }
            foreach (var name in closed.Names) _frames[^1].Names.Add(name);
        }

        internal RewriteState CreateFragmentState()
        {
            var clone = new RewriteState();
            foreach (var frame in _frames)
                foreach (var name in frame.Names)
                    clone._frames[0].Names.Add(name);
            return clone;
        }
    }
}
