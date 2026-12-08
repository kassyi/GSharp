namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The call of a delegate. <c>f(x)</c> and <c>f.Invoke(x)</c> are one operation: Roslyn binds both to the
/// <c>Invoke</c> method of the delegate type (<c>Binder_Invocation.BindDelegateInvocation</c>), so the transpiler
/// writes the delegate value and its arguments for both.
/// </summary>
internal static class DelegateInvocation
{
    /// <summary>Whether <paramref name="method"/> is the <c>Invoke</c> method of a delegate type.</summary>
    public static bool IsDelegateInvoke(IMethodSymbol method) => method.MethodKind == MethodKind.DelegateInvoke;

    /// <summary>
    /// The expression that holds the delegate of <paramref name="call"/>: <c>f</c> for <c>f(x)</c> and for
    /// <c>f.Invoke(x)</c> (also <c>(f).Invoke(x)</c>); the callee expression for any other call.
    /// </summary>
    public static ExpressionSyntax GetDelegateExpression(InvocationExpressionSyntax call, IMethodSymbol target) =>
        IsDelegateInvoke(target) &&
        call.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access
            ? access.Expression
            : call.Expression;

    /// <summary>
    /// Whether an argument of <paramref name="call"/> assigns the local or parameter that holds the called delegate
    /// (<c>p((p = Negate)(2))</c>, <c>p(Take(ref p))</c>): C# calls the delegate that <c>p</c> held before the arguments.
    /// </summary>
    public static bool ArgumentsWriteDelegate(
        InvocationExpressionSyntax call,
        ExpressionSyntax delegateExpression,
        SemanticModel model)
    {
        if (delegateExpression.UnwrapParentheses() is not IdentifierNameSyntax identifier ||
            model.GetSymbol(identifier) is not ({ } variable and (ILocalSymbol or IParameterSymbol)))
        {
            return false;
        }

        foreach (var node in call.ArgumentList.DescendantNodes())
        {
            var written = node switch
            {
                AssignmentExpressionSyntax assignment => assignment.Left,
                ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword } argument =>
                    argument.Expression,
                _ => null
            };
            if (written is not null &&
                written.UnwrapParentheses() is IdentifierNameSyntax name &&
                SymbolEqualityComparer.Default.Equals(model.GetSymbol(name), variable))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether <paramref name="node"/> is <c>f.Invoke</c> used as a method group, <c>Func&lt;int, int&gt; g = f.Invoke;</c>
    /// (not the callee of a call): it converts to the delegate that <c>f</c> holds, so it is written as <c>f</c>.
    /// </summary>
    public static bool IsInvokeMethodGroup(MemberAccessExpressionSyntax node, ISymbol? symbol) =>
        symbol is IMethodSymbol method &&
        IsDelegateInvoke(method) &&
        node.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
        !(node.Parent is InvocationExpressionSyntax call && call.Expression == node);
}
