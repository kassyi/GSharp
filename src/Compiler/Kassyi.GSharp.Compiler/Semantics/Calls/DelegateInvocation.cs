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
    /// <c>f.Invoke(x)</c> (also <c>(f).Invoke(x)</c>); the callee expression for any other call, <c>s.F</c> of
    /// <c>s.F(x)</c> included, where <c>F</c> is a field or property that holds the delegate (the member access names the
    /// delegate, not its <c>Invoke</c>).
    /// </summary>
    public static ExpressionSyntax GetDelegateExpression(InvocationExpressionSyntax call, IMethodSymbol target,
        SemanticModel model) =>
        IsDelegateInvoke(target) &&
        call.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access &&
        model.GetSymbol(access) is IMethodSymbol method && IsDelegateInvoke(method)
            ? access.Expression
            : call.Expression;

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
