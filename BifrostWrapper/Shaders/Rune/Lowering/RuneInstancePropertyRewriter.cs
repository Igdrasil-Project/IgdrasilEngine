using System.Text;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;

/// <summary>
/// Lowers local InstanceProperties reads to direct instance-buffer reads while preserving
/// validation, failure zeroing and root index evaluation semantics.
/// </summary>
internal sealed class RuneInstancePropertyRewriter
{
    private static readonly Regex IdentifierPattern = new(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.CultureInvariant);

    private readonly IReadOnlyDictionary<string, ForgeRuneInstanceLayout> _layouts;

    internal RuneInstancePropertyRewriter(IReadOnlyDictionary<string, ForgeRuneInstanceLayout> layouts)
    {
        _layouts = layouts;
    }

    internal string Rewrite(string source)
    {
        if (string.IsNullOrEmpty(source) || _layouts.Count == 0) return source;
        var tokens = RuneSlangLexer.Tokenize(source);
        if (tokens.Count == 0) return source;
        var analysis = Analyze(tokens, source);
        if (analysis.Candidates.All(candidate => candidate.Unsafe)) return source;
        Validate(analysis, tokens, source);
        return Apply(analysis, tokens, source);
    }

    private Analysis Analyze(List<RuneSlangToken> tokens, string source)
    {
        var analysis = new Analysis(tokens);
        var frames = new Stack<ScopeFrame>();
        frames.Push(analysis.GlobalScope);
        var pending = new List<(string Name, Variable? Variable)>();
        var parenDepth = 0;
        var expectTypeBody = false;

        for (var index = 0; index < tokens.Count;)
        {
            var token = tokens[index];
            var scope = frames.Peek();
            analysis.TokenScopes[index] = scope;
            if (token.Kind == RuneSlangTokenKind.Directive)
            {
                index++;
                continue;
            }
            if (token.Text == "{")
            {
                var frame = new ScopeFrame(scope, index) { IsTypeBody = expectTypeBody };
                expectTypeBody = false;
                foreach (var (name, variable) in pending) frame.Bindings[name] = variable;
                pending.Clear();
                frames.Push(frame);
                index++;
                continue;
            }
            if (token.Text == "}")
            {
                if (frames.Count > 1)
                {
                    var popped = frames.Pop();
                    popped.EndToken = index;
                }
                expectTypeBody = false;
                index++;
                continue;
            }
            if (token.Text == "(")
            {
                parenDepth++;
                index++;
                continue;
            }
            if (token.Text == ")")
            {
                if (parenDepth > 0) parenDepth--;
                index++;
                continue;
            }
            if (token.Text == ";")
            {
                if (parenDepth == 0) pending.Clear();
                index++;
                continue;
            }
            if (token.Kind != RuneSlangTokenKind.Identifier)
            {
                index++;
                continue;
            }
            if (token.Text is "struct" or "interface" or "class")
            {
                expectTypeBody = true;
                index++;
                continue;
            }
            if (RuneSlangSyntax.IsMemberOrNamespaceAccess(tokens, index))
            {
                index++;
                continue;
            }
            if (token.Text is "let" or "var" or "auto")
            {
                if (index + 1 < tokens.Count && tokens[index + 1].Kind == RuneSlangTokenKind.Identifier)
                {
                    var nameIndex = index + 1;
                    var name = tokens[nameIndex].Text;
                    analysis.IgnoredTokens.Add(nameIndex);
                    analysis.TokenScopes[index] = scope;
                    analysis.TokenScopes[nameIndex] = scope;
                    if (parenDepth == 0 && !scope.IsTypeBody && nameIndex + 2 < tokens.Count && tokens[nameIndex + 1].Text == "=" &&
                        TryParseGetCall(tokens, nameIndex + 2, out var getLayout, out var getQualifier, out var argStart, out var argEnd, out var callEnd) &&
                        callEnd + 1 < tokens.Count && tokens[callEnd + 1].Text == ";")
                    {
                        var candidate = CreateVariable(analysis, scope, name, nameIndex, getLayout, getQualifier, SourceKind.Get, tokens, argStart, argEnd, callEnd + 1);
                        candidate.BindingTokenIndex = nameIndex;
                        candidate.StatementStart = tokens[index].Start;
                        candidate.StatementEnd = tokens[callEnd + 1].End;
                        candidate.StatementRemovable = IsRemovableStatement(tokens, index, callEnd + 1, source);
                        if (!candidate.StatementRemovable) candidate.Unsafe = true;
                        Bind(analysis, scope, name, candidate, index, nameIndex);
                        index = nameIndex + 1;
                        continue;
                    }
                    Bind(analysis, scope, name, null, index, nameIndex);
                    index = nameIndex + 1;
                    continue;
                }
            }
            if (RuneSlangSyntax.TryReadQualifiedName(tokens, index, out var qualifiedParts, out var qualifiedEnd))
            {
                var lastPart = qualifiedParts[^1];
                if (lastPart == "InstanceProperties" && _layouts.TryGetValue(RuneSlangSyntax.QualifierOf(qualifiedParts), out var declarationLayout) &&
                    qualifiedEnd + 1 < tokens.Count && tokens[qualifiedEnd + 1].Kind == RuneSlangTokenKind.Identifier)
                {
                    var nameIndex = qualifiedEnd + 1;
                    var name = tokens[nameIndex].Text;
                    for (var fill = index; fill <= nameIndex; fill++) analysis.TokenScopes[fill] = scope;
                    analysis.IgnoredTokens.Add(nameIndex);
                    HandleInstanceDeclaration(analysis, tokens, pending, parenDepth, scope, index, nameIndex, declarationLayout,
                        RuneSlangSyntax.QualifierOf(qualifiedParts), source);
                    index = nameIndex + 1;
                    continue;
                }
                if (lastPart is "GetInstanceProperties" or "TryGetInstanceProperties" &&
                    _layouts.TryGetValue(RuneSlangSyntax.QualifierOf(qualifiedParts), out var callLayout) &&
                    qualifiedEnd + 1 < tokens.Count && tokens[qualifiedEnd + 1].Text == "(")
                {
                    var open = qualifiedEnd + 1;
                    var close = RuneSlangSyntax.FindMatching(tokens, open, "(", ")");
                    if (close > open)
                    {
                        for (var fill = index; fill <= close; fill++) analysis.TokenScopes[fill] = scope;
                        if (lastPart == "TryGetInstanceProperties")
                            HandleTryGetCall(analysis, tokens, scope, index, open, close, callLayout,
                                RuneSlangSyntax.QualifierOf(qualifiedParts));
                        index = close + 1;
                        continue;
                    }
                }
                if (qualifiedParts.Count > 1)
                {
                    for (var fill = index; fill <= qualifiedEnd; fill++) analysis.TokenScopes[fill] = scope;
                    index = qualifiedEnd + 1;
                    continue;
                }
            }
            if (RuneSlangSyntax.LooksLikeDeclarationName(tokens, index))
            {
                analysis.IgnoredTokens.Add(index);
                if (parenDepth > 0) pending.Add((token.Text, null));
                else Bind(analysis, scope, token.Text, null, index, index);
                index++;
                continue;
            }
            index++;
        }
        analysis.Candidates.AddRange(analysis.Discovered);
        return analysis;
    }

    private void HandleInstanceDeclaration(
        Analysis analysis,
        List<RuneSlangToken> tokens,
        List<(string Name, Variable? Variable)> pending,
        int parenDepth,
        ScopeFrame scope,
        int typeStart,
        int nameIndex,
        ForgeRuneInstanceLayout layout,
        string qualifier,
        string source)
    {
        var name = tokens[nameIndex].Text;
        if (scope.IsTypeBody || parenDepth > 0)
        {
            if (parenDepth > 0) pending.Add((name, null));
            else Bind(analysis, scope, name, null, typeStart, nameIndex);
            return;
        }
        var next = nameIndex + 1;
        if (next < tokens.Count && tokens[next].Text == ";")
        {
            var candidate = CreateVariable(analysis, scope, name, nameIndex, layout, qualifier, SourceKind.None, tokens, nameIndex, nameIndex, next);
            candidate.BindingTokenIndex = nameIndex;
            candidate.StatementStart = tokens[typeStart].Start;
            candidate.StatementEnd = tokens[next].End;
            candidate.StatementRemovable = IsRemovableStatement(tokens, typeStart, next, source);
            Bind(analysis, scope, name, candidate, typeStart, nameIndex);
            return;
        }
        if (next < tokens.Count && tokens[next].Text == "=" && TryParseGetCall(tokens, next + 1, out var getLayout, out var getQualifier, out var argStart, out var argEnd, out var callEnd))
        {
            if (!ReferenceEquals(getLayout, layout) || callEnd + 1 >= tokens.Count || tokens[callEnd + 1].Text != ";")
            {
                Bind(analysis, scope, name, null, typeStart, nameIndex);
                return;
            }
            var candidate = CreateVariable(analysis, scope, name, nameIndex, layout, qualifier, SourceKind.Get, tokens, argStart, argEnd, callEnd + 1);
            candidate.BindingTokenIndex = nameIndex;
            candidate.StatementStart = tokens[typeStart].Start;
            candidate.StatementEnd = tokens[callEnd + 1].End;
            candidate.StatementRemovable = IsRemovableStatement(tokens, typeStart, callEnd + 1, source);
            if (!candidate.StatementRemovable) candidate.Unsafe = true;
            Bind(analysis, scope, name, candidate, typeStart, nameIndex);
            return;
        }
        Bind(analysis, scope, name, null, typeStart, nameIndex);
    }

    private Variable CreateVariable(
        Analysis analysis,
        ScopeFrame scope,
        string name,
        int nameIndex,
        ForgeRuneInstanceLayout layout,
        string qualifier,
        SourceKind kind,
        List<RuneSlangToken> tokens,
        int argStart,
        int argEnd,
        int bindingEndToken)
    {
        var variable = new Variable(name, layout, qualifier, scope, nameIndex)
        {
            Kind = kind,
            BindingEndToken = bindingEndToken
        };
        if (argEnd > argStart)
        {
            variable.IndexStartToken = argStart;
            variable.IndexEndToken = argEnd;
            variable.IndexStartChar = tokens[argStart].Start;
            variable.IndexEndChar = tokens[argEnd - 1].End;
        }
        analysis.Discovered.Add(variable);
        analysis.CandidateNames.Add(name);
        return variable;
    }

    private void HandleTryGetCall(
        Analysis analysis,
        List<RuneSlangToken> tokens,
        ScopeFrame scope,
        int nameStart,
        int open,
        int close,
        ForgeRuneInstanceLayout layout,
        string qualifier)
    {
        var arguments = SplitArguments(tokens, open, close);
        if (arguments.Count != 2) return;
        var (argStart, argEnd) = arguments[0];
        var (targetStart, targetEnd) = arguments[1];
        while (targetStart < targetEnd && tokens[targetStart].Text is "out" or "inout" or "in") targetStart++;
        if (argEnd <= argStart || targetEnd - targetStart != 1 || tokens[targetStart].Kind != RuneSlangTokenKind.Identifier) return;
        var targetToken = targetStart;
        var targetName = tokens[targetToken].Text;
        if (!TryLookup(scope, targetName, out var found, out var candidate) || !found || candidate is null)
            return;
        analysis.IgnoredTokens.Add(targetToken);
        if (candidate.Unsafe || candidate.Kind != SourceKind.None || !ReferenceEquals(candidate.Layout, layout))
        {
            candidate.Unsafe = true;
            return;
        }
        candidate.Kind = SourceKind.TryGet;
        candidate.BindingTokenIndex = nameStart;
        candidate.IndexStartToken = argStart;
        candidate.IndexEndToken = argEnd;
        candidate.IndexStartChar = tokens[argStart].Start;
        candidate.IndexEndChar = tokens[argEnd - 1].End;
        candidate.BindingEndToken = close;
        candidate.CallStartChar = tokens[nameStart].Start;
        candidate.CallEndChar = tokens[close].End;
        candidate.CallQualifier = qualifier;
    }

    private static void Bind(Analysis analysis, ScopeFrame scope, string name, Variable? variable, int startToken, int endToken)
    {
        if (scope.Bindings.TryGetValue(name, out var existing) && existing is not null && !ReferenceEquals(existing, variable))
            existing.Unsafe = true;
        scope.Bindings[name] = variable;
        if (variable is not null)
            analysis.CandidateNames.Add(name);
        for (var index = startToken; index <= endToken && index < analysis.TokenScopes.Length; index++)
            analysis.TokenScopes[index] = scope;
    }

    private bool TryParseGetCall(
        List<RuneSlangToken> tokens,
        int start,
        out ForgeRuneInstanceLayout layout,
        out string qualifier,
        out int argStart,
        out int argEnd,
        out int close)
    {
        layout = null!;
        qualifier = string.Empty;
        argStart = argEnd = close = -1;
        if (start >= tokens.Count || tokens[start].Kind != RuneSlangTokenKind.Identifier) return false;
        if (!RuneSlangSyntax.TryReadQualifiedName(tokens, start, out var parts, out var nameEnd) || parts[^1] != "GetInstanceProperties") return false;
        qualifier = RuneSlangSyntax.QualifierOf(parts);
        if (!_layouts.TryGetValue(qualifier, out layout!)) return false;
        if (nameEnd + 1 >= tokens.Count || tokens[nameEnd + 1].Text != "(") return false;
        var open = nameEnd + 1;
        close = RuneSlangSyntax.FindMatching(tokens, open, "(", ")");
        if (close < 0) return false;
        var arguments = SplitArguments(tokens, open, close);
        if (arguments.Count != 1) return false;
        (argStart, argEnd) = arguments[0];
        return argEnd > argStart;
    }

    private static List<(int Start, int End)> SplitArguments(IReadOnlyList<RuneSlangToken> tokens, int open, int close)
    {
        var result = new List<(int Start, int End)>();
        var depth = 0;
        var start = open + 1;
        for (var index = open + 1; index < close; index++)
        {
            var text = tokens[index].Text;
            if (text is "(" or "[" or "{") depth++;
            else if (text is ")" or "]" or "}") depth--;
            else if (text == "," && depth == 0)
            {
                result.Add((start, index));
                start = index + 1;
            }
        }
        if (start < close) result.Add((start, close));
        return result;
    }

    private static bool IsRemovableStatement(List<RuneSlangToken> tokens, int startToken, int semicolonToken, string source)
    {
        if (startToken > 0)
        {
            var previous = tokens[startToken - 1];
            if (previous.Kind != RuneSlangTokenKind.Directive && previous.Text is not ("{" or "}" or ";"))
                return false;
        }
        var text = source[tokens[startToken].Start..tokens[semicolonToken].End];
        return !text.Contains("//", StringComparison.Ordinal) && !text.Contains("/*", StringComparison.Ordinal);
    }

    private static bool TryLookup(ScopeFrame? scope, string name, out bool found, out Variable? variable)
    {
        for (var frame = scope; frame is not null; frame = frame.Parent)
        {
            if (frame.Bindings.TryGetValue(name, out variable))
            {
                found = true;
                return true;
            }
        }
        found = false;
        variable = null;
        return false;
    }

    private void Validate(Analysis analysis, List<RuneSlangToken> tokens, string source)
    {
        var candidates = analysis.Candidates;
        var candidateNames = analysis.CandidateNames;
        foreach (var tokenIndex in Enumerable.Range(0, tokens.Count))
        {
            var token = tokens[tokenIndex];
            if (token.Kind != RuneSlangTokenKind.Identifier || analysis.IgnoredTokens.Contains(tokenIndex)) continue;
            var scope = analysis.TokenScopes[tokenIndex];
            if (scope is null) continue;
            if (!TryLookup(scope, token.Text, out var found, out var variable) || !found || variable is null || variable.Unsafe) continue;
            if (RuneSlangSyntax.IsMemberOrNamespaceAccess(tokens, tokenIndex) || (tokenIndex + 1 < tokens.Count && tokens[tokenIndex + 1].Text == "::")) continue;
            if (tokenIndex + 1 < tokens.Count && tokens[tokenIndex + 1].Text == "(")
            {
                variable.Unsafe = true;
                continue;
            }
            var operations = RuneSlangSyntax.ParsePostfixChain(tokens, tokenIndex + 1, out var lastToken);
            var chainEnd = lastToken >= tokenIndex ? lastToken : tokenIndex;
            if (operations.Count == 0 || operations[0].IsIndex)
            {
                variable.Unsafe = true;
                continue;
            }
            if (!variable.Layout.Layout.TryGetNumericProperty(operations[0].Member, out var property))
            {
                variable.Unsafe = true;
                continue;
            }
            if (RuneSlangSyntax.IsLValueContext(tokens, tokenIndex, chainEnd))
            {
                variable.Unsafe = true;
                continue;
            }
            if (tokenIndex <= variable.BindingTokenIndex)
            {
                variable.Unsafe = true;
                continue;
            }
            variable.Uses.Add(new FieldUse(tokenIndex, chainEnd, property, operations.Skip(1).ToList()));
        }

        foreach (var candidate in candidates)
        {
            if (candidate.Unsafe) continue;
            if (candidate.Kind == SourceKind.None || candidate.IndexEndToken <= candidate.IndexStartToken)
            {
                candidate.Unsafe = true;
                continue;
            }
            var indexText = source[candidate.IndexStartChar..candidate.IndexEndChar];
            if (indexText.Contains('\n') || indexText.Contains('\r') ||
                indexText.Contains("//", StringComparison.Ordinal) || indexText.Contains("/*", StringComparison.Ordinal))
            {
                candidate.Unsafe = true;
                continue;
            }
            if (ContainsCandidateName(indexText, candidateNames))
            {
                candidate.Unsafe = true;
                continue;
            }
            if (!IsSideEffectFreeIndex(tokens, candidate.IndexStartToken, candidate.IndexEndToken))
            {
                candidate.Unsafe = true;
                continue;
            }
            if (CandidateIndexIsModified(analysis, tokens, candidate, source))
            {
                candidate.Unsafe = true;
                continue;
            }
            foreach (var use in candidate.Uses)
            {
                foreach (var operation in use.Operations)
                {
                    if (!operation.IsIndex) continue;
                    var inner = source[operation.InnerStart..operation.InnerEnd];
                    if (ContainsCandidateName(inner, candidateNames))
                    {
                        candidate.Unsafe = true;
                        break;
                    }
                }
                if (candidate.Unsafe) break;
                if (!TryBuildInstanceExpression(candidate, use.Property, use.Operations, source, out var expression))
                {
                    candidate.Unsafe = true;
                    break;
                }
                use.Expression = expression;
            }
        }
    }

    private static bool TryGetConstantIndex(RunePostfixOperation operation, string source, out int value)
    {
        value = 0;
        var text = source[operation.InnerStart..operation.InnerEnd];
        if (text.Contains('\n') || text.Contains('\r')) return false;
        return RuneSlangSyntax.TryParseIndexLiteral(text, out value);
    }

    private static bool ContainsCandidateName(string text, HashSet<string> names)
    {
        foreach (Match match in IdentifierPattern.Matches(text))
            if (names.Contains(match.Value)) return true;
        return false;
    }

    private bool IsSideEffectFreeIndex(List<RuneSlangToken> tokens, int start, int end)
    {
        for (var index = start; index < end; index++)
        {
            var token = tokens[index];
            if (token.Text is "=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^=" or "<<=" or ">>=" or "++" or "--" or "new" or "delete")
                return false;
            if (token.Kind == RuneSlangTokenKind.Identifier && index + 1 < end && tokens[index + 1].Text == "(")
            {
                if (!RuneSlangSyntax.IsZeroEffectCallName(token.Text)) return false;
            }
        }
        return true;
    }

    private bool CandidateIndexIsModified(Analysis analysis, List<RuneSlangToken> tokens, Variable candidate, string source)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var index = candidate.IndexStartToken; index < candidate.IndexEndToken; index++)
        {
            var token = tokens[index];
            if (token.Kind != RuneSlangTokenKind.Identifier || RuneSlangSyntax.IsMemberOrNamespaceAccess(tokens, index)) continue;
            if (RuneSlangSyntax.IsBuiltinTypeName(token.Text) || RuneSlangSyntax.IsZeroEffectCallName(token.Text)) continue;
            if (index + 1 < candidate.IndexEndToken && tokens[index + 1].Text == "(") continue;
            names.Add(token.Text);
        }
        if (names.Count == 0) return false;
        var scope = candidate.Scope;
        var end = scope.EndToken >= 0 ? Math.Min(scope.EndToken, tokens.Count) : tokens.Count;
        for (var index = candidate.BindingEndToken + 1; index < end; index++)
        {
            var token = tokens[index];
            if (token.Kind != RuneSlangTokenKind.Identifier || !names.Contains(token.Text)) continue;
            if (RuneSlangSyntax.IsMemberOrNamespaceAccess(tokens, index)) continue;
            if (RuneSlangSyntax.LooksLikeDeclarationName(tokens, index) && index != candidate.NameToken) return true;
            if (index > 0 && tokens[index - 1].Text is "++" or "--") return true;
            var scan = index + 1;
            if (scan < tokens.Count && tokens[scan].Text is "++" or "--") return true;
            while (scan < tokens.Count)
            {
                if (tokens[scan].Text == "." && scan + 1 < tokens.Count && tokens[scan + 1].Kind == RuneSlangTokenKind.Identifier)
                {
                    scan += 2;
                    continue;
                }
                if (tokens[scan].Text == "[")
                {
                    var matching = RuneSlangSyntax.FindMatching(tokens, scan, "[", "]");
                    if (matching < 0) break;
                    scan = matching + 1;
                    continue;
                }
                break;
            }
            if (scan < tokens.Count && tokens[scan].Text is "=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^=" or "<<=" or ">>=" or "++" or "--")
                return true;
        }
        return false;
    }

    private bool TryBuildInstanceExpression(
        Variable candidate,
        ForgeNumericProperty property,
        List<RunePostfixOperation> operations,
        string source,
        out string expression)
    {
        expression = string.Empty;
        var prefix = candidate.Qualifier;
        var index = source[candidate.IndexStartChar..candidate.IndexEndChar].Trim();
        var wordOffset = $"{property.Offset / sizeof(uint)}u";
        string Helper(string name) => $"{prefix}_RuneInstance{name}";

        if (property.IsScalar)
        {
            if (operations.Count != 0 && !(property.Type == IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPropertyType.Float &&
                operations.Count == 1 && !operations[0].IsIndex &&
                RuneSlangSyntax.TryNormalizeSwizzle(operations[0].Member, 1, out var scalarSwizzle) && scalarSwizzle == "x"))
                return false;
            var word = $"{Helper("Word")}({index}, {wordOffset})";
            expression = property.Type switch
            {
                IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPropertyType.Bool => $"({word} != 0u)",
                IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPropertyType.Int => $"asint({word})",
                IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPropertyType.UInt => word,
                _ => $"asfloat({word})"
            };
            return true;
        }
        if (property.IsVector)
        {
            var helperName = property.ComponentCount switch { 2 => "Float2", 3 => "Float3", _ => "Float4" };
            var baseValue = $"{Helper(helperName)}({index}, {wordOffset})";
            if (operations.Count == 0)
            {
                expression = baseValue;
                return true;
            }
            var current = baseValue;
            var width = property.ComponentCount;
            for (var operationIndex = 0; operationIndex < operations.Count; operationIndex++)
            {
                var operation = operations[operationIndex];
                if (!operation.IsIndex)
                {
                    if (!RuneSlangSyntax.TryNormalizeSwizzle(operation.Member, width, out var swizzle)) return false;
                    current = $"({current}).{swizzle}";
                    width = swizzle.Length;
                    continue;
                }
                if (TryGetConstantIndex(operation, source, out var constant))
                {
                    if (constant >= width) return false;
                    current = $"({current}).{RuneSlangSyntax.ComponentName(constant)}";
                }
                else
                {
                    var inner = source[operation.InnerStart..operation.InnerEnd];
                    current = $"({current})[{inner}]";
                }
                width = 1;
                if (operationIndex + 1 < operations.Count && operations[operationIndex + 1].IsIndex) return false;
            }
            expression = current;
            return true;
        }
        if (!property.IsMatrix) return false;
        var dimension = property.MatrixSize;
        var matrixName = dimension switch { 2 => "Matrix2", 3 => "Matrix3", _ => "Matrix4" };
        if (operations.Count == 0)
        {
            expression = $"{Helper(matrixName)}({index}, {wordOffset})";
            return true;
        }
        if (!operations[0].IsIndex) return false;
        string rowCall;
        var rowText = source[operations[0].InnerStart..operations[0].InnerEnd];
        if (TryGetConstantIndex(operations[0], source, out var rowConstant))
        {
            if (rowConstant >= dimension) return false;
            rowCall = $"{Helper($"Row{dimension}")}({index}, {wordOffset}, {rowConstant}u)";
        }
        else
        {
            rowCall = $"{Helper($"Row{dimension}")}({index}, {wordOffset}, uint({rowText}))";
        }
        if (operations.Count == 1)
        {
            expression = rowCall;
            return true;
        }
        if (operations.Count != 2) return false;
        var second = operations[1];
        if (!second.IsIndex)
        {
            if (!RuneSlangSyntax.TryNormalizeSwizzle(second.Member, dimension, out var swizzle)) return false;
            expression = $"({rowCall}).{swizzle}";
            return true;
        }
        var columnText = source[second.InnerStart..second.InnerEnd];
        if (TryGetConstantIndex(second, source, out var columnConstant))
        {
            if (columnConstant >= dimension) return false;
            expression = $"({rowCall}).{RuneSlangSyntax.ComponentName(columnConstant)}";
            return true;
        }
        expression = $"({rowCall})[{columnText}]";
        return true;
    }

    private static string Apply(Analysis analysis, List<RuneSlangToken> tokens, string source)
    {
        var edits = new List<TextEdit>();
        foreach (var candidate in analysis.Candidates)
        {
            if (candidate.Unsafe) continue;
            if (candidate.StatementRemovable && candidate.StatementEnd > candidate.StatementStart)
                edits.Add(new(candidate.StatementStart, candidate.StatementEnd, Blank(candidate.StatementStart, candidate.StatementEnd, source)));
            if (candidate.Kind == SourceKind.TryGet && candidate.CallEndChar > candidate.CallStartChar)
            {
                var index = source[candidate.IndexStartChar..candidate.IndexEndChar].Trim();
                var replacement = $"{candidate.CallQualifier}_RuneInstanceValid({index})";
                edits.Add(new(candidate.CallStartChar, candidate.CallEndChar, replacement));
            }
            foreach (var use in candidate.Uses)
            {
                edits.Add(new(tokens[use.StartToken].Start, tokens[use.EndToken].End, use.Expression));
            }
        }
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

    private static string Blank(int start, int end, string source)
    {
        var builder = new StringBuilder(end - start);
        for (var index = start; index < end; index++)
            builder.Append(source[index] is '\n' or '\r' ? source[index] : ' ');
        return builder.ToString();
    }

    private readonly record struct TextEdit(int Start, int End, string Replacement);

    private enum SourceKind { None, Get, TryGet }

    private sealed class ScopeFrame(ScopeFrame? parent, int startToken)
    {
        internal ScopeFrame? Parent { get; } = parent;
        internal int StartToken { get; } = startToken;
        internal int EndToken { get; set; } = -1;
        internal bool IsTypeBody { get; init; }
        internal Dictionary<string, Variable?> Bindings { get; } = new(StringComparer.Ordinal);
    }

    private sealed class Variable(string name, ForgeRuneInstanceLayout layout, string qualifier, ScopeFrame scope, int nameToken)
    {
        internal string Name { get; } = name;
        internal ForgeRuneInstanceLayout Layout { get; } = layout;
        internal string Qualifier { get; } = qualifier;
        internal ScopeFrame Scope { get; } = scope;
        internal int NameToken { get; } = nameToken;
        internal SourceKind Kind { get; set; }
        internal bool Unsafe { get; set; }
        internal int BindingTokenIndex { get; set; }
        internal string CallQualifier { get; set; } = string.Empty;
        internal int IndexStartToken { get; set; }
        internal int IndexEndToken { get; set; }
        internal int IndexStartChar { get; set; }
        internal int IndexEndChar { get; set; }
        internal int BindingEndToken { get; set; }
        internal int StatementStart { get; set; }
        internal int StatementEnd { get; set; }
        internal bool StatementRemovable { get; set; }
        internal int CallStartChar { get; set; }
        internal int CallEndChar { get; set; }
        internal List<FieldUse> Uses { get; } = [];
    }

    private sealed class FieldUse(int startToken, int endToken, ForgeNumericProperty property, List<RunePostfixOperation> operations)
    {
        internal int StartToken { get; } = startToken;
        internal int EndToken { get; } = endToken;
        internal ForgeNumericProperty Property { get; } = property;
        internal List<RunePostfixOperation> Operations { get; } = operations;
        internal string Expression { get; set; } = string.Empty;
    }

    private sealed class Analysis(List<RuneSlangToken> tokens)
    {
        internal ScopeFrame[] TokenScopes { get; } = new ScopeFrame[tokens.Count];
        internal ScopeFrame GlobalScope { get; } = new ScopeFrame(null, 0) { EndToken = tokens.Count };
        internal HashSet<int> IgnoredTokens { get; } = [];
        internal List<Variable> Discovered { get; } = [];
        internal List<Variable> Candidates { get; } = [];
        internal HashSet<string> CandidateNames { get; } = new(StringComparer.Ordinal);
    }
}
