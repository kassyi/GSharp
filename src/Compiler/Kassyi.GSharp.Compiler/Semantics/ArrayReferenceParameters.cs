namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// How a kernel takes a <c>ref</c> or <c>out</c> parameter of an array-like type (<c>T[]</c>, a span, a memory, a
/// segment, an <c>ImmutableArray&lt;T&gt;</c>, or a <c>Nullable</c> of one): a <c>ref</c> parameter that the kernel
/// never assigns is passed as a value, as a parameter without <c>ref</c> is; an <c>out</c> parameter, or a <c>ref</c>
/// one that the kernel may assign, is passed as the address of a slot that the launcher reads back and resolves to one
/// of the launch's arrays, as C# would have assigned it.
/// </summary>
/// <remarks>
/// The device signature, the launchers of both dialects and the parameter space check read this one decision, so they
/// cannot disagree on whether the kernel takes a value or a pointer. It reads only the syntax of the kernel's
/// declaration, by name, so that every caller (with or without a compilation, before or after lowering) gets the same
/// answer; a name that a lambda or local function declares again counts as the parameter, which only passes a value
/// that is never assigned through a slot as well.
/// </remarks>
internal static class ArrayReferenceParameters
{
    /// <summary>
    /// Whether <paramref name="parameter"/> is an array-like <c>ref</c> or <c>out</c> parameter of a kernel that the
    /// kernel may assign: an <c>out</c> parameter, or a <c>ref</c> one that the kernel's body writes (an assignment, also
    /// in a deconstruction, a <c>ref</c> or <c>out</c> argument, or a <c>ref</c> taken of it, in lambdas and local
    /// functions as well).
    /// </summary>
    public static bool IsWritten(IParameterSymbol parameter) =>
        IsKernelArrayReference(parameter) && (parameter.RefKind == RefKind.Out || BodyWrites(parameter));

    /// <summary>
    /// Whether <paramref name="parameter"/> is an array-like <c>ref</c> parameter of a kernel that the kernel never
    /// assigns, which the device takes as a value.
    /// </summary>
    public static bool IsPassedByValue(IParameterSymbol parameter) =>
        IsKernelArrayReference(parameter) && parameter.RefKind == RefKind.Ref && !BodyWrites(parameter);

    private static bool IsKernelArrayReference(IParameterSymbol parameter) =>
        parameter is { RefKind: RefKind.Ref or RefKind.Out, ContainingSymbol: IMethodSymbol method } &&
        method.HasAttribute(KnownAttributes.GpuKernel) &&
        (parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type).IsArrayLikeType();

    // A kernel without syntax (from metadata) is never transpiled; it counts as written, the form that is always correct
    private static bool BodyWrites(IParameterSymbol parameter)
    {
        if (parameter.ContainingSymbol is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            return true;
        }

        return method.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .Any(parameter.Name, static (reference, name) => reference.GetSyntax()
                .DescendantNodes()
                .AsStackEnumerable()
                .Any(name, static (node, n) => WritesName(node, n))
            );
    }

    private static bool WritesName(SyntaxNode node, string name) => node switch
    {
        AssignmentExpressionSyntax assignment => TargetsName(assignment.Left, name),
        ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword } argument =>
            TargetsName(argument.Expression, name),
        RefExpressionSyntax refExpression => TargetsName(refExpression.Expression, name),
        ForEachVariableStatementSyntax forEach => TargetsName(forEach.Variable, name),
        PrefixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
        } prefix => TargetsName(prefix.Operand, name),
        PostfixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
        } postfix => TargetsName(postfix.Operand, name),
        _ => false
    };

    // Whether target is the name, or a tuple that names it (a deconstruction assigns each of its elements)
    private static bool TargetsName(ExpressionSyntax target, string name)
    {
        target = target.UnwrapParentheses();
        if (target is TupleExpressionSyntax tuple)
        {
            return tuple.Arguments
                .AsStackEnumerable()
                .Any(name, static (argument, n) => TargetsName(argument.Expression, n));
        }

        return target is IdentifierNameSyntax identifier && identifier.Identifier.ValueText == name;
    }
}
