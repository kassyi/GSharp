using System.Numerics;
using Kassyi.GSharp.Compiler.Analysis.Checks;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The bounds check of an element of a fixed-size array that the device code reads without a length: a stack array
/// (<c>T name[N]</c>) and an <c>[InlineArray]</c> struct, whose element C# reads and stores with
/// <see cref="IndexOutOfRangeException"/> for an index outside <c>[0, N)</c> (semantics charter §3), and an element of
/// an <c>ArraySegment&lt;T&gt;</c>, whose indexer throws <see cref="ArgumentOutOfRangeException"/> (a default segment
/// has no elements). The index of a stack array and an <c>[InlineArray]</c> goes through the Prelude helper
/// <c>__gsharp_element_index(&lt;index&gt;, N, &lt;site&gt;)</c>, and the element of a segment through
/// <c>__gsharp_segment_at(&lt;segment&gt;, &lt;index&gt;, &lt;site&gt;)</c>. Both fail on the native CPU build and the
/// checked CUDA build and leave the release CUDA build as it was.
/// </summary>
/// <remarks>
/// <para>
/// No check is written where the access is proven to be in range, as RyuJIT drops a range check that its assertions
/// prove (<c>dotnet/runtime</c> <c>src/coreclr/jit/rangecheck.cpp</c>): a constant index inside the array (a literal
/// that lowering wrote for an unrolled <c>Gpu.ForUnroll</c> body included), an index whose type cannot leave it
/// (<see cref="OperationRanges"/>), an index masked by a constant (<c>x &amp; 7</c> is in <c>[0, 7]</c> for any
/// <c>x</c>), and the variable of a counted <c>for</c> loop whose bound is the length of the array and whose body does
/// not write it (<see cref="IsLoopVariableInRange"/>). Nothing else is proven: the offsets of a loop variable
/// (<c>w[i - 2]</c>) are checked.
/// </para>
/// <para>
/// A node that lowering wrote is checked like one that was written, except the element of a lowered <c>foreach</c>
/// (<see cref="InRangeElementAnnotationKind"/>), whose index is in range by construction. An access
/// that no analysis can place is therefore checked, never left out.
/// </para>
/// </remarks>
internal static class ElementBounds
{
    /// <summary>The text of the error of a registered site of a stack array or an <c>[InlineArray]</c> element.</summary>
    public const string SiteMessage = "Index was outside the bounds of the array.";

    /// <summary>
    /// Annotation kind of an element access that lowering wrote where the index is in range by construction: the
    /// element of the source array of a lowered <c>foreach</c>, indexed by the loop variable that counts up to the
    /// length. The check leaves it out; every other access that lowering made is checked.
    /// </summary>
    public const string InRangeElementAnnotationKind = "GSharpInRangeElement";

    /// <summary>The trap kind of the site ID, which tells the site apart from another trap at the same place.</summary>
    public const string TrapKind = "ElementBounds";

    /// <summary>The trap kind of the site of an <c>ArraySegment&lt;T&gt;</c> element.</summary>
    public const string SegmentTrapKind = "SegmentIndex";

    // A loop step this large could wrap the variable of the loop around before the condition sees it
    private const int MaxLoopStep = 1 << 20;

    /// <summary>
    /// The length of the stack array or <c>[InlineArray]</c> that <paramref name="node"/> indexes when the access needs
    /// the check of its index: <see langword="false"/> for any other access and for one that is proven to be in range.
    /// </summary>
    public static bool TryGetCheckedLength(ElementAccessExpressionSyntax node, SemanticModel model, out int length)
    {
        if (!TryGetFixedLength(node, model, out length))
        {
            return false;
        }

        return !IsInRange(node.ArgumentList.Arguments[0].Expression, length, node, model);
    }

    /// <summary>
    /// Whether <paramref name="node"/> is an element of an <c>ArraySegment&lt;T&gt;</c>, whose indexer fails for an
    /// index outside the segment, and for any index of a default one.
    /// </summary>
    public static bool IsSegmentElement(ElementAccessExpressionSyntax node, SemanticModel model) =>
        node.ArgumentList.Arguments is [{ RefKindKeyword.RawKind: (int)SyntaxKind.None, Expression: var index }] &&
        ArrayViewMethods.IsArraySegment(model.GetTypeSymbol(node.Expression)) &&
        !ArrayNullCheck.IsIndexOrRange(index, model) &&
        !IsInRangeByLowering(node);

    private static bool TryGetFixedLength(ElementAccessExpressionSyntax node, SemanticModel model, out int length)
    {
        length = 0;
        if (node.ArgumentList.Arguments is not [{ RefKindKeyword.RawKind: (int)SyntaxKind.None, Expression: var index }] ||
            ArrayNullCheck.IsIndexOrRange(index, model) ||
            IsInRangeByLowering(node))
        {
            return false;
        }

        // A pointer from stackalloc has a length too, but p[-1] is pointer arithmetic: C# has no bounds for it
        if (model.GetTypeSymbol(node.Expression) is not IPointerTypeSymbol &&
            StackArrayLocals.TryGetLength(node.Expression, model, out length))
        {
            return true;
        }

        // The access of an [InlineArray] is no indexer call of the struct (a user-defined this[...] is a property
        // reference); a node that has no operation of its own (lowering wrote it) is the access of the array as well
        if (model.GetSafeOperation(node) is not IPropertyReferenceOperation &&
            model.GetTypeSymbol(node.Expression)?.GetAttribute(KnownAttributes.InlineArray) is
            {
                ConstructorArguments: [{ Value: int count and >= 0 }]
            })
        {
            length = count;
            return true;
        }

        return false;
    }

    // The element of a lowered foreach: the loop variable counts from 0 below the length of the array it indexes
    private static bool IsInRangeByLowering(SyntaxNode node) =>
        node.HasAnnotations(InRangeElementAnnotationKind);

    private static bool IsInRange(ExpressionSyntax index, int length, SyntaxNode access, SemanticModel model)
    {
        if (TryGetConstant(index, model, out var constant))
        {
            return constant >= 0 && constant < length;
        }

        if (model.GetSafeOperation(index) is { } operation &&
            ((OperationRanges.Of(operation) is { } range && range.Min >= 0 && range.Max < length) ||
             (MaskLimit(operation) is { } limit && limit < length)))
        {
            return true;
        }

        return IsLoopVariableInRange(index, length, access, model);
    }

    // The largest value of x & c with a constant c that is not negative: the result has no bit the mask lacks, whatever
    // the sign of x. RyuJIT bounds the result of an AND by the mask in the same way
    private static BigInteger? MaskLimit(IOperation operation)
    {
        if (operation is not IBinaryOperation { OperatorKind: BinaryOperatorKind.And, OperatorMethod: null } binary)
        {
            return null;
        }

        // Both operands constant is a constant of its own, which the caller took before
        return MaskOf(binary.LeftOperand) ?? MaskOf(binary.RightOperand);
    }

    private static BigInteger? MaskOf(IOperation operand) =>
        operand.ConstantValue is { HasValue: true, Value: { } value } &&
        IntegerSemantics.TryGetInteger(value, out var mask) && mask >= 0
            ? mask
            : null;

    /// <summary>
    /// Whether <paramref name="index"/> is the variable of a counted <c>for</c> loop around <paramref name="access"/>
    /// whose values inside the body all lie in <c>[0, length)</c>: a loop that counts up from a constant that is not
    /// negative while the variable stays below a bound of at most <paramref name="length"/>, or counts down from a
    /// constant below <paramref name="length"/> while it stays at or above zero, and whose body does not write the
    /// variable (an assignment, a step, a <c>ref</c>, <c>out</c> or <c>in</c> argument, <c>&amp;</c>, a <c>ref</c>
    /// local).
    /// </summary>
    internal static bool IsLoopVariableInRange(ExpressionSyntax index, int length, SyntaxNode access,
        SemanticModel model)
    {
        if (index.UnwrapParentheses() is not IdentifierNameSyntax name ||
            model.GetSymbol(name) is not ILocalSymbol { Type.SpecialType: SpecialType.System_Int32 } local)
        {
            return false;
        }

        foreach (var ancestor in access.Ancestors())
        {
            // The body of a lambda or a local function runs where it is called, not where the loop counts
            if (ancestor is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or QueryExpressionSyntax)
            {
                return false;
            }

            if (ancestor is not ForStatementSyntax loop ||
                !TryFindDeclarator(loop, local, model, out var declarator))
            {
                continue;
            }

            // The condition and the steps run outside the body, where the variable may not have been checked yet
            return loop.Statement.Span.Contains(access.Span) &&
                   IsCountedWithin(loop, local, declarator, length, model) &&
                   BodyLeavesAlone(loop, declarator, local, model);
        }

        return false;
    }

    // The scan of a body is the same for every element access in it, so the answer is kept for the loop variable: each
    // access in a loop would otherwise run the data flow analysis of the body again. The cache lives with the semantic
    // model (the answer depends on the other files of the compilation) and only holds a loop of the tree of the model;
    // a lowered loop is analyzed every time (and is refused by MayChangeThroughFlow)
    private static readonly ConditionalWeakTable<SemanticModel, ConcurrentDictionary<int, bool>> s_untouched = new();

    private static bool BodyLeavesAlone(ForStatementSyntax loop, VariableDeclaratorSyntax declarator,
        ILocalSymbol local, SemanticModel model)
    {
        if (loop.SyntaxTree != model.SyntaxTree)
        {
            return !WritesLocal(loop.Statement, local, model) && !MayChangeThroughFlow(loop.Statement, local, model);
        }

        var cache = s_untouched.GetOrCreateValue(model);
        if (cache.TryGetValue(declarator.SpanStart, out var known))
        {
            return known;
        }

        known = !WritesLocal(loop.Statement, local, model) && !MayChangeThroughFlow(loop.Statement, local, model);
        cache[declarator.SpanStart] = known;
        return known;
    }

    private static bool TryFindDeclarator(ForStatementSyntax loop, ILocalSymbol local, SemanticModel model,
        [NotNullWhen(true)] out VariableDeclaratorSyntax? declarator)
    {
        declarator = null;
        // A second declarator runs after the first and may change the variable (for (int i = 0, j = (i -= 5); ...))
        if (loop.Declaration is not { Variables.Count: 1 } declaration)
        {
            return false;
        }

        foreach (var candidate in declaration.Variables)
        {
            if (SymbolEqualityComparer.Default.Equals(model.GetSymbol(candidate), local))
            {
                declarator = candidate;
                return true;
            }
        }

        return false;
    }

    // for (int i = <c0>; i < <bound>; i++) and for (int i = <c0>; i >= 0; i--) with the bound the length
    private static bool IsCountedWithin(ForStatementSyntax loop, ILocalSymbol local, VariableDeclaratorSyntax declarator,
        int length, SemanticModel model)
    {
        if (declarator.Initializer?.Value is not { } initial ||
            loop.Condition is not BinaryExpressionSyntax condition ||
            loop.Incrementors is not [{ } step] ||
            !IsLocal(condition.Left, local, model))
        {
            return false;
        }

        if (TryGetStep(step, local, model, out var delta))
        {
            return delta > 0
                ? IsAscendingWithin(initial, condition, delta, length, model)
                : IsDescendingWithin(initial, condition, length, model);
        }

        return false;
    }

    // The initial value is not negative and every value the body sees has passed i < bound or i <= bound
    private static bool IsAscendingWithin(ExpressionSyntax initial, BinaryExpressionSyntax condition, int step,
        int length, SemanticModel model)
    {
        if (!TryGetConstant(initial, model, out var start) || start < 0 || length > int.MaxValue - step)
        {
            return false;
        }

        if (!TryGetBound(condition.Right, model, out var bound))
        {
            return false;
        }

        return condition.Kind() switch
        {
            SyntaxKind.LessThanExpression => bound <= length,
            SyntaxKind.LessThanOrEqualExpression => bound < length,
            _ => false
        };
    }

    // The initial value is below the length and every value the body sees has passed i >= bound or i > bound
    private static bool IsDescendingWithin(ExpressionSyntax initial, BinaryExpressionSyntax condition, int length,
        SemanticModel model)
    {
        if (!TryGetBound(initial, model, out var start) || start >= length ||
            !TryGetConstant(condition.Right, model, out var bound))
        {
            return false;
        }

        return condition.Kind() switch
        {
            SyntaxKind.GreaterThanOrEqualExpression => bound >= 0,
            SyntaxKind.GreaterThanExpression => bound >= -1,
            _ => false
        };
    }

    // A step of the loop variable: i++ and ++i (1), i-- and --i (-1), i += c (c) and i -= c (-c) for a constant c of at
    // least 1
    private static bool TryGetStep(ExpressionSyntax step, ILocalSymbol local, SemanticModel model, out int delta)
    {
        delta = 0;
        switch (step)
        {
            case PostfixUnaryExpressionSyntax { Operand: var operand } postfix when IsLocal(operand, local, model):
                delta = postfix.Kind() switch
                {
                    SyntaxKind.PostIncrementExpression => 1,
                    SyntaxKind.PostDecrementExpression => -1,
                    _ => 0
                };
                break;
            case PrefixUnaryExpressionSyntax { Operand: var operand } prefix when IsLocal(operand, local, model):
                delta = prefix.Kind() switch
                {
                    SyntaxKind.PreIncrementExpression => 1,
                    SyntaxKind.PreDecrementExpression => -1,
                    _ => 0
                };
                break;
            case AssignmentExpressionSyntax assignment when
                IsLocal(assignment.Left, local, model) &&
                TryGetConstant(assignment.Right, model, out var amount) &&
                amount >= 1 && amount <= MaxLoopStep:
                delta = assignment.Kind() switch
                {
                    SyntaxKind.AddAssignmentExpression => (int)amount,
                    SyntaxKind.SubtractAssignmentExpression => -(int)amount,
                    _ => 0
                };
                break;
        }

        return delta != 0;
    }

    // The bound of a loop or the start of a descending one, as an int that C# computes without wrapping around: a
    // constant, the length of a stack array or an [InlineArray] (a.Length), or that length minus a constant that is not
    // negative (a.Length - 1). The length is not negative, so the difference stays inside int; a longer expression
    // (a.Length - int.MaxValue - int.MaxValue) wraps around at run time where this analysis does not, and is refused
    internal static bool TryGetBound(ExpressionSyntax expression, SemanticModel model, out BigInteger bound)
    {
        if (TryGetConstant(expression, model, out bound))
        {
            return true;
        }

        expression = expression.UnwrapParentheses();
        if (IsFixedLength(expression, model, out var length))
        {
            bound = length;
            return true;
        }

        if (expression is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.SubtractExpression } difference &&
            IsFixedLength(difference.Left.UnwrapParentheses(), model, out length) &&
            model.GetTypeSymbol(difference)?.SpecialType == SpecialType.System_Int32 &&
            model.GetTypeSymbol(difference.Right)?.SpecialType == SpecialType.System_Int32 &&
            TryGetConstant(difference.Right, model, out var right) &&
            right >= 0)
        {
            bound = length - right;
            return true;
        }

        bound = default;
        return false;
    }

    // a.Length of a stack array or an [InlineArray]
    private static bool IsFixedLength(ExpressionSyntax expression, SemanticModel model, out int length)
    {
        length = 0;
        return expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Length", Expression: var array } &&
               StackArrayLocals.TryGetLength(array, model, out length);
    }

    private static bool TryGetConstant(ExpressionSyntax expression, SemanticModel model, out BigInteger value)
    {
        value = default;

        // A literal is its own value. One that lowering wrote in place of a variable (the index of an unrolled
        // Gpu.ForUnroll body) has no constant in the model, which maps it to the variable it replaced
        if (expression.UnwrapParentheses() is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NumericLiteralExpression } literal)
        {
            return literal.Token.Value is { } literalValue && IntegerSemantics.TryGetInteger(literalValue, out value);
        }

        return model.GetSafeConstantValue(expression) is { HasValue: true, Value: { } constant } &&
               IntegerSemantics.TryGetInteger(constant, out value);
    }

    private static bool IsLocal(ExpressionSyntax expression, ILocalSymbol local, SemanticModel model) =>
        expression.UnwrapParentheses() is IdentifierNameSyntax name &&
        name.Identifier.Text == local.Name &&
        SymbolEqualityComparer.Default.Equals(model.GetSymbol(name), local);

    // Whether the body may change the variable: it is the target of an assignment or a step, or leaves by reference.
    // An element or a member that has the variable in its index (a[i] = 0) does not change the variable
    private static bool WritesLocal(StatementSyntax body, ILocalSymbol local, SemanticModel model) =>
        body.DescendantNodes()
            .AsStackEnumerable()
            .Any((local, model), static (node, state) => node switch
            {
                AssignmentExpressionSyntax assignment => IsTargetOf(assignment.Left, state.local, state.model),
                PrefixUnaryExpressionSyntax prefix =>
                    prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression
                        or SyntaxKind.AddressOfExpression &&
                    IsTargetOf(prefix.Operand, state.local, state.model),
                PostfixUnaryExpressionSyntax postfix =>
                    postfix.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression &&
                    IsTargetOf(postfix.Operand, state.local, state.model),
                ArgumentSyntax { RefKindKeyword.RawKind: not (int)SyntaxKind.None } argument =>
                    IsTargetOf(argument.Expression, state.local, state.model),
                RefExpressionSyntax reference => IsTargetOf(reference.Expression, state.local, state.model),
                _ => false
            });

    // The variable itself, in parentheses, or one of the elements of a deconstruction target (i, j)
    private static bool IsTargetOf(ExpressionSyntax expression, ILocalSymbol local, SemanticModel model) =>
        expression.UnwrapParentheses() switch
        {
            IdentifierNameSyntax => IsLocal(expression, local, model),
            TupleExpressionSyntax tuple => tuple.Arguments
                .AsStackEnumerable()
                .Any((local, model), static (argument, state) => IsTargetOf(argument.Expression, state.local, state.model)),
            _ => false
        };

    // What the syntax of the body does not show: a write through the by-ref receiver of a this ref extension method or
    // through any by-ref parameter (Skip(this ref int)), a capture by a lambda or a query clause, an address taken. The
    // data flow of Roslyn and the by-ref arguments of the operation tree say so; an analysis that does not succeed, and
    // a loop that is not in the tree of the model (lowering rewrote it), prove nothing
    private static bool MayChangeThroughFlow(StatementSyntax body, ILocalSymbol local, SemanticModel model)
    {
        if (body.SyntaxTree != model.SyntaxTree)
        {
            return true;
        }

        var flow = model.AnalyzeDataFlow(body);
        if (flow is not { Succeeded: true } ||
            flow.WrittenInside.AsStackEnumerable().Any(local, static (symbol, state) => IsSame(symbol, state)) ||
            flow.UnsafeAddressTaken.AsStackEnumerable().Any(local, static (symbol, state) => IsSame(symbol, state)) ||
            flow.CapturedInside.AsStackEnumerable().Any(local, static (symbol, state) => IsSame(symbol, state)))
        {
            return true;
        }

        return body.DescendantNodes()
            .AsStackEnumerable()
            .Any((local, model), static (node, state) =>
                node is IdentifierNameSyntax name &&
                IsLocal(name, state.local, state.model) &&
                state.model.GetOperation(name)?.Parent is IArgumentOperation { Parameter.RefKind: not RefKind.None });
    }

    private static bool IsSame(ISymbol symbol, ILocalSymbol local) => SymbolEqualityComparer.Default.Equals(symbol, local);
}
