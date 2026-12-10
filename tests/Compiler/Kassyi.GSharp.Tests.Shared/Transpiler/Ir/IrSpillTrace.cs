#nullable enable
using Kassyi.GSharp.Compiler;
using Kassyi.GSharp.Compiler.Analysis;
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Classifying;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Splitting;
using Kassyi.GSharp.Compiler.Lowering;
using System.Text;
using Microsoft.CodeAnalysis.Text;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// What a statement evaluates before its split points, as a list of tokens in the order the lowered code runs them:
/// <c>spill(&lt;source&gt;)</c> (an operand evaluated into a temporary), <c>split(&lt;source&gt;)</c> (a call that
/// splits), <c>check(&lt;source&gt;)</c> (a location evaluated for its checks only, which the syntax-based passes
/// never write) and <c>cond{&lt;branch&gt;|&lt;branch&gt;}</c> (a conditional expression written as an <c>if</c>).
/// Read from the output of the syntax-based passes and from the split plan of the IR, so that the two can be
/// compared. The store that completes a compound assignment evaluates nothing new and has no token.
/// </summary>
internal static class IrSpillTrace
{
    // The names of the temporaries the lowering evaluates an operand into before a split
    private static readonly string[] s_tempPrefixes =
    [
        GSharpInternalNames.Lowering.ArgumentTempPrefix,
        GSharpInternalNames.Lowering.WarpTempPrefix,
        GSharpInternalNames.Lowering.CallTempPrefix,
        GSharpInternalNames.Lowering.ConditionTempPrefix
    ];

    /// <summary>
    /// One token, with the span of the source it stands for (for a conditional, of its first inner token).
    /// </summary>
    public readonly record struct Token(string Text, TextSpan Span);

    /// <summary>The tokens of the plan of one statement.</summary>
    public static List<Token> Of(ImmutableArray<IrSpillStep> steps, SourceText text)
    {
        var tokens = new List<Token>();
        foreach (var step in steps)
        {
            if (step is IrSpillCompoundStore)
            {
                continue;
            }

            tokens.Add(step switch
            {
                IrSpillValue => Leaf("spill", step.Node.Source.Span, text),
                IrSpillSplit => Leaf("split", step.Node.Source.Span, text),
                IrSpillCheck => Leaf("check", step.Node.Source.Span, text),
                IrSpillConditional conditional => Conditional(
                    conditional.Branches.Select(branch => Of(branch, text)).ToList(), step.Node.Source.Span),
                _ => throw new InvalidOperationException("Unknown step " + step.GetType().Name)
            });
        }

        return tokens;
    }

    /// <summary>
    /// The tokens of the plan as the syntax-based passes decide it: without the spills they do not make (an earlier
    /// operand, a target part, a compound read, a spill before a split inside a conditional) and with every
    /// conditional written as an <c>if</c> before the rest of its statement or branch, except <c>??</c>, which they do
    /// not lower. They make no check either.
    /// </summary>
    public static List<Token> AsSyntaxPassesDo(
        ImmutableArray<IrSpillStep> steps,
        SourceText text,
        HashSet<IrExpression>? structDeviceReceivers = null,
        Dictionary<IrExpression, string>? irOnlySpills = null)
    {
        var conditionals = new List<Token>();
        var rest = new List<Token>();
        foreach (var step in steps)
        {
            switch (step)
            {
                case IrSpillValue spill when IsMadeBySyntaxPasses(spill, structDeviceReceivers, irOnlySpills):
                    rest.Add(Leaf("spill", step.Node.Source.Span, text));
                    break;
                case IrSpillSplit:
                    rest.Add(Leaf("split", step.Node.Source.Span, text));
                    break;
                case IrSpillConditional { Node: IrCoalesce } coalesce:
                    // The syntax passes do not lower ??: its right operand runs unconditionally, in place
                    rest.AddRange(AsSyntaxPassesDo(coalesce.Branches[0], text, structDeviceReceivers, irOnlySpills));
                    break;
                case IrSpillConditional conditional:
                    conditionals.Add(Conditional(
                        conditional.Branches
                            .Select(branch => AsSyntaxPassesDo(branch, text, structDeviceReceivers, irOnlySpills))
                            .ToList(),
                        step.Node.Source.Span));
                    break;
            }
        }

        return [.. conditionals, .. rest];
    }

    /// <summary>Whether the syntax-based passes make the spill of this step.</summary>
    public static bool IsMadeBySyntaxPasses(
        IrSpillValue step,
        HashSet<IrExpression>? structDeviceReceivers = null,
        Dictionary<IrExpression, string>? irOnlySpills = null) =>
        !step.ForcedByConditional &&
        irOnlySpills?.ContainsKey(step.Node) != true &&
        (step.Role is IrSpillRole.SplitArgument or IrSpillRole.LeftOperand ||
         (step.Role is IrSpillRole.EarlierOperand or IrSpillRole.TargetPart &&
          structDeviceReceivers != null &&
          structDeviceReceivers.Contains(step.Node)));

    /// <summary>
    /// Collects the receivers (and location parts of address receivers) and earlier operands before the last
    /// split-holding argument of non-splitting struct instance <c>[GpuDeviceFunction]</c> calls in
    /// <paramref name="statement"/>, which the syntax passes spill.
    /// </summary>
    public static HashSet<IrExpression> CollectStructDeviceReceivers(IrStatement statement)
    {
        var receivers = new HashSet<IrExpression>();
        foreach (var node in IrNodeChildren.DescendantsAndSelf(statement))
        {
            if (node is IrCall
                {
                    Receiver: { } receiver,
                    Classification.Split.IsSplit: false,
                    Method:
                    {
                        MethodKind: MethodKind.Ordinary,
                        IsStatic: false,
                        ReducedFrom: null,
                        ContainingType.IsValueType: true
                    } method
                } call &&
                method.OriginalDefinition.HasAttribute(KnownAttributes.GpuDeviceFunction))
            {
                AddReceiverParts(receiver, receivers);
                var ordered = call.Arguments.OrderBy(static a => a.EvaluationIndex).ToArray();
                var lastSplit = Array.FindLastIndex(ordered, static a => ContainsUnconditionalSplit(a.Value));
                for (var i = 0; i < lastSplit; i++)
                {
                    var value = ordered[i].Value;
                    if (value.Category is IrCategory.Location or IrCategory.ReadOnlyLocation)
                    {
                        AddLocationParts(value, receivers);
                    }
                    else
                    {
                        receivers.Add(value);
                        if (value is IrConversion { IsImplicit: true } conversion)
                        {
                            receivers.Add(conversion.Operand);
                        }
                    }
                }
            }
        }

        return receivers;
    }

    /// <summary>
    /// The operands of <paramref name="statement"/> that the plan evaluates before the split and the syntax-based
    /// passes never do, each with the reason: the array of an element that its own index writes, and the receiver of a
    /// member that C# calls on a copy of a read-only variable. Each is one the plan (<paramref name="steps"/>) really
    /// spills, and the second under the planner's own condition (the method <paramref name="enclosing"/> is the one the
    /// call is in, and an argument holds a split or writes the receiver of a call that splits), so that no other spill
    /// of the same node is taken for it.
    /// </summary>
    public static Dictionary<IrExpression, string> CollectIrOnlySpills(IrStatement statement,
        Compilation compilation, HashSet<IrExpression> structDeviceReceivers, IMethodSymbol enclosing,
        IEnumerable<IrSpillStep> steps)
    {
        var spilled = new HashSet<IrExpression>(ReferenceEqualityComparer.Instance);
        CollectSpilled(steps, spilled);
        var spills = new Dictionary<IrExpression, string>();
        foreach (var node in IrNodeChildren.DescendantsAndSelf(statement))
        {
            switch (node)
            {
                case IrElementReference { Receiver: var array } element
                    when spilled.Contains(array) &&
                         IrStayInPlace.WithoutBuiltInImplicitConversions(array) is IrVariableReference &&
                         IrEffects.Of(array, compilation)
                             .InterferesWith(IrStayInPlace.EffectsOf(element.Index, compilation)):
                    spills[array] = "#991 the array of an element, which the index of the element writes";
                    break;
                case IrCall { Receiver: { } receiver } call
                    when spilled.Contains(receiver) && !structDeviceReceivers.Contains(receiver) &&
                         IrReadOnlyReceivers.IsCopiedBeforeTheCall(receiver, call.Method, enclosing) &&
                         ArgumentsReachTheCall(call, receiver, compilation):
                    spills[receiver] = "#991 the copy of a read-only receiver that the method writes";
                    break;
            }
        }

        return spills;
    }

    private static void CollectSpilled(IEnumerable<IrSpillStep> steps, HashSet<IrExpression> spilled)
    {
        foreach (var step in steps)
        {
            switch (step)
            {
                case IrSpillValue:
                    spilled.Add(step.Node);
                    break;
                case IrSpillConditional conditional:
                    foreach (var branch in conditional.Branches)
                    {
                        CollectSpilled(branch, spilled);
                    }

                    break;
            }
        }
    }

    // As IrSpillPlanner.PlanCall asks: an argument holds a split, by the marks of the call, or the call splits and an
    // argument writes what the receiver reads
    private static bool ArgumentsReachTheCall(IrCall call, IrExpression receiver, Compilation compilation)
    {
        var marks = IrSplitMarks.Of(call, SemanticModelExtensions.GetSyntaxTrees(compilation)[call.Source.TreeOrdinal]);
        if (call.Arguments.Any(argument => marks.Holds(argument.Value)))
        {
            return true;
        }

        var arguments = default(ExpressionEffects);
        foreach (var argument in call.Arguments)
        {
            arguments = arguments.Union(IrStayInPlace.EffectsOf(argument.Value, compilation));
        }

        return call.Classification.Split.IsSplit &&
               IrStayInPlace.EffectsOf(receiver, compilation).InterferesWith(arguments);
    }

    private static bool ContainsUnconditionalSplit(IrNode node)
    {
        if (node is IrCall { Classification.Split.IsSplit: true })
        {
            return true;
        }

        foreach (var child in IrNodeChildren.Of(node))
        {
            if (!IrSplitMarks.IsConditionalOperand(node, child) &&
                ContainsUnconditionalSplit(child))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddReceiverParts(IrExpression receiver, HashSet<IrExpression> parts)
    {
        parts.Add(receiver);
        AddLocationParts(receiver, parts);
    }

    private static void AddLocationParts(IrExpression location, HashSet<IrExpression> parts)
    {
        switch (location)
        {
            case IrConversion conversion:
                parts.Add(conversion.Operand);
                AddLocationParts(conversion.Operand, parts);
                break;
            case IrElementReference element:
                parts.Add(element.Receiver);
                parts.Add(element.Index);
                AddLocationParts(element.Receiver, parts);
                break;
            case IrFieldReference { Receiver: { } inner }:
                parts.Add(inner);
                AddLocationParts(inner, parts);
                break;
            case IrPropertyReference { Property.IsIndexer: true, Receiver.Type.IsRefLikeType: true } spanElement:
                parts.Add(spanElement.Receiver);
                AddLocationParts(spanElement.Receiver, parts);
                foreach (var argument in spanElement.Arguments)
                {
                    parts.Add(argument.Value);
                }

                break;
        }
    }

    /// <summary>
    /// The tokens of a list of statements put out by the syntax-based passes, in the order they run. The tokens of
    /// nested statements follow those of the statement that holds them; each token is attributed to its statement by
    /// its span afterwards.
    /// </summary>
    public static List<Token> Of(IEnumerable<StatementSyntax> statements, SourceText text)
    {
        var tokens = new List<Token>();
        var conditionPending = false;
        foreach (var statement in statements)
        {
            // { var t = <location>; }: the check of a location, which only the split pass of the IR writes
            if (statement is BlockSyntax { Statements: [var only] } check && !HasOriginalSpan(check) &&
                TempDeclaration(only) is ({ } checkName, { } location) &&
                checkName.StartsWith(GSharpInternalNames.Lowering.ArgumentTempPrefix, StringComparison.Ordinal))
            {
                tokens.Add(Leaf("check", OriginalSpan(location.UnwrapParentheses()), text));
                continue;
            }

            if (TempDeclaration(statement) is ({ } name, { } initializer))
            {
                if (name.StartsWith(GSharpInternalNames.Lowering.ArgumentTempPrefix, StringComparison.Ordinal))
                {
                    tokens.Add(Leaf("spill", OriginalSpan(initializer.UnwrapParentheses()), text));
                }
                else
                {
                    tokens.AddRange(Splits(initializer, text));
                    conditionPending |= name.StartsWith(GSharpInternalNames.Lowering.ConditionTempPrefix,
                        StringComparison.Ordinal);
                }

                continue;
            }

            if (conditionPending && statement is IfStatementSyntax @if && !HasOriginalSpan(@if))
            {
                conditionPending = false;
                tokens.AddRange(Splits(@if.Condition, text));
                var branches = new List<List<Token>> { Of(StatementsOf(@if.Statement), text) };
                if (@if.Else is { } @else)
                {
                    branches.Add(Of(StatementsOf(@else.Statement), text));
                }

                tokens.Add(Conditional(branches, default));
                continue;
            }

            tokens.AddRange(Splits(statement, text));
            foreach (var nested in NestedStatements(statement))
            {
                tokens.AddRange(Of(StatementsOf(nested), text));
            }
        }

        return tokens;
    }

    /// <summary>The tokens as one line.</summary>
    public static string Print(IEnumerable<Token> tokens) => string.Join(" ", tokens.Select(static t => t.Text));

    /// <summary>
    /// <paramref name="node"/> with the temporaries of the lowering numbered again, per prefix, in the order they first
    /// appear: two outputs that differ only in where a method started counting compare equal.
    /// </summary>
    public static TNode RenumberTemporaries<TNode>(TNode node) where TNode : SyntaxNode =>
        (TNode)new TemporaryRenumbering().Visit(node);

    // Renames each identifier with a prefix of a temporary to <prefix><n>, n counted per prefix
    private sealed class TemporaryRenumbering : CSharpSyntaxRewriter
    {
        private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

        public override SyntaxToken VisitToken(SyntaxToken token)
        {
            if (!token.IsKind(SyntaxKind.IdentifierToken) ||
                s_tempPrefixes.FirstOrDefault(prefix => token.ValueText.StartsWith(prefix, StringComparison.Ordinal))
                    is not { } prefix)
            {
                return token;
            }

            if (!_names.TryGetValue(token.ValueText, out var name))
            {
                var count = _counts.TryGetValue(prefix, out var counted) ? counted : 0;
                _counts[prefix] = count + 1;
                name = prefix + count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                _names[token.ValueText] = name;
            }

            return SyntaxFactory.Identifier(token.LeadingTrivia, name, token.TrailingTrivia);
        }
    }

    private static Token Leaf(string kind, TextSpan span, SourceText text) =>
        new($"{kind}({Squeeze(text.ToString(span))})", span);

    // cond{a|b}; the span is that of the first inner token, which lies in the conditional
    private static Token Conditional(List<List<Token>> branches, TextSpan fallbackSpan)
    {
        var first = branches.SelectMany(static b => b).Select(static t => (TextSpan?)t.Span).FirstOrDefault();
        return new Token("cond{" + string.Join("|", branches.Select(Print)) + "}", first ?? fallbackSpan);
    }

    /// <summary><paramref name="source"/> on one line, each run of white space one space.</summary>
    public static string Squeeze(string source)
    {
        var squeezed = new StringBuilder(source.Length);
        foreach (var c in source)
        {
            if (!char.IsWhiteSpace(c))
            {
                squeezed.Append(c);
            }
            else if (squeezed.Length > 0 && squeezed[^1] != ' ')
            {
                squeezed.Append(' ');
            }
        }

        if (squeezed.Length > 0 && squeezed[^1] == ' ')
        {
            squeezed.Length--;
        }

        return squeezed.ToString();
    }

    // The calls that split in the statement's own expressions (not in nested statements or lambdas), outermost first
    private static IEnumerable<Token> Splits(SyntaxNode node, SourceText text) =>
        node.DescendantNodesAndSelf(child =>
                child == node || child is not (StatementSyntax or LambdaExpressionSyntax
                    or AnonymousMethodExpressionSyntax))
            .OfType<InvocationExpressionSyntax>()
            .Where(static invocation =>
                invocation.HasAnnotations(LoweringAnnotations.SuspendingCallAnnotationKind) ||
                invocation.HasAnnotations(LoweringAnnotations.SyncIntrinsicAnnotationKind))
            .Select(invocation => Leaf("split", OriginalSpanOfNearest(invocation), text));

    // The statements directly below a statement: the bodies of if, else, blocks, loops and switch sections
    private static IEnumerable<StatementSyntax> NestedStatements(StatementSyntax statement) =>
        statement.DescendantNodes(child => child == statement || child is not StatementSyntax)
            .OfType<StatementSyntax>();

    private static IEnumerable<StatementSyntax> StatementsOf(StatementSyntax statement) =>
        statement is BlockSyntax block ? block.Statements : [statement];

    // 'var <name> = <initializer>;' with a name of a temporary of the lowering
    private static (string? Name, ExpressionSyntax? Initializer) TempDeclaration(StatementSyntax statement) =>
        statement is LocalDeclarationStatementSyntax
        {
            Declaration.Variables: [{ Identifier.ValueText: var name, Initializer.Value: var initializer }]
        } && s_tempPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))
            ? (name, initializer)
            : (null, null);

    private static bool HasOriginalSpan(SyntaxNode node) =>
        node.HasAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind);

    // A call that a pre-lowering expansion wrote (the barriers of Gpu.SyncGrid(body)) stands for the source it was
    // written for
    private static TextSpan OriginalSpanOfNearest(SyntaxNode node) =>
        OriginalSpan(node.AncestorsAndSelf().First(HasOriginalSpan));

    private static TextSpan OriginalSpan(SyntaxNode node)
    {
        var annotation = node.GetAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind).FirstOrDefault();
        return LoweringAnnotations.TryParseOriginalSpanData(annotation?.Data, out var start, out var length, out _,
            out _)
            ? new TextSpan(start, length)
            : throw new InvalidOperationException($"'{node}' has no original span.");
    }
}
