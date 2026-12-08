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
}
