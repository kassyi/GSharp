using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The null check of a delegate call: <c>f(x)</c> and <c>f.Invoke(x)</c> throw <see cref="NullReferenceException"/> when
/// <c>f</c> is null, after the delegate and the arguments are evaluated. The delegate goes through the Prelude helper
/// <c>__gsharp_delegate_call(&lt;delegate&gt;)(&lt;site&gt;, &lt;arguments&gt;)</c>. In a kernel body the place is a
/// site of the kernel's error site table, so the host exception carries it on CUDA as well.
/// </summary>
/// <remarks>
/// <para>
/// On the device a delegate is the closure or function pointer it was made from, which is never null, so the helper
/// adds no compare and no branch for it: only the null literal of a delegate type is a value of its own (a tag type
/// whose call fails). This is the check placed in a branch that only an unmatched case reaches (semantics charter §3),
/// not a new check of a run-time value.
/// </para>
/// <para>
/// No check is emitted where the delegate cannot be null: a lambda, an anonymous method, a method group, or a local that
/// nothing writes after such an initializer. A delegate made from another delegate (<c>new D(f)</c>, <c>f.Invoke</c>) is
/// as null as that delegate is. A delegate that a user-defined conversion gives is the result of its operator, so it is
/// never proven from its operand.
/// </para>
/// </remarks>
internal static class DelegateNullCheck
{
    /// <summary>The text of the error of a registered site, whose place the error site table holds.</summary>
    public const string SiteMessage = "G#: a null delegate is invoked";

    /// <summary>The trap kind of the site ID, which tells the site apart from another trap at the same place.</summary>
    internal const string TrapKind = "DelegateNull";

    /// <summary>Whether a call of <paramref name="delegateExpression"/> needs the null check.</summary>
    public static bool NeedsCheck(ExpressionSyntax delegateExpression, SemanticModel semanticModel) =>
        !IsProvenNonNull(delegateExpression, semanticModel);

    /// <summary>
    /// Whether <paramref name="expression"/>, of a delegate type, cannot be null where it is called (symbol-based only, as
    /// <see cref="NonNullProof"/>).
    /// </summary>
    public static bool IsProvenNonNull(ExpressionSyntax expression, SemanticModel model)
    {
        // A user-defined conversion to the delegate type (Func<int> f = s; (Func<int>)s) is the result of its operator,
        // which may be null whatever its operand is
        if (model.GetSafeConversion(expression).IsUserDefined)
        {
            return false;
        }

        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return IsProvenNonNull(parenthesized.Expression, model);
            case PostfixUnaryExpressionSyntax suppressed
                when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                return IsProvenNonNull(suppressed.Operand, model);
            case CastExpressionSyntax cast:
                return model.GetSafeOperation(cast) is not IConversionOperation { Conversion.IsUserDefined: true } &&
                       IsProvenNonNull(cast.Expression, model);
            case ConditionalExpressionSyntax conditional:
                return IsProvenNonNull(conditional.WhenTrue, model) && IsProvenNonNull(conditional.WhenFalse, model);
            case AnonymousFunctionExpressionSyntax:
                return true;
            // new D(x) is as null as x is: a delegate made from a null delegate is not made (the creation is rejected
            // in a kernel, GSH0001, so this branch is reached only where that rule has reported already)
            case BaseObjectCreationExpressionSyntax { ArgumentList.Arguments: [var created] }:
                return IsProvenNonNull(created.Expression, model);
            case IdentifierNameSyntax or MemberAccessExpressionSyntax:
                return model.GetSymbol(expression) switch
                {
                    // f.Invoke as a method group is the delegate f
                    IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } when expression is MemberAccessExpressionSyntax access =>
                        IsProvenNonNull(access.Expression, model),
                    // A method group converted to a delegate
                    IMethodSymbol => true,
                    ILocalSymbol local => NonNullProof.IsUnwrittenLocal(local, model.Compilation, out var initializer,
                                              out var initializerModel) &&
                                          IsProvenNonNull(initializer, initializerModel),
                    _ => false
                };
            default:
                return false;
        }
    }

    /// <summary>
    /// The operand that <paramref name="node"/> compares with a null delegate when it is a delegate:
    /// <c>f == null</c>, <c>null != f</c>, <c>f == default</c>, <c>f == (Func&lt;int, int&gt;)null</c> and the like;
    /// <see langword="null"/> otherwise.
    /// </summary>
    public static ExpressionSyntax? GetNullTestOperand(BinaryExpressionSyntax node, SemanticModel model)
    {
        if (!node.IsKind(SyntaxKind.EqualsExpression) && !node.IsKind(SyntaxKind.NotEqualsExpression))
        {
            return null;
        }

        if (IsNullDelegateLiteral(node.Left) && IsDelegate(model.GetTypeSymbol(node.Right)))
        {
            return node.Right;
        }

        return IsNullDelegateLiteral(node.Right) && IsDelegate(model.GetTypeSymbol(node.Left))
            ? node.Left
            : null;
    }

    /// <summary>
    /// Whether <paramref name="expression"/> is written as the null delegate: <c>null</c>, <c>default</c> or
    /// <c>default(D)</c>, also in parentheses, suppressed with <c>!</c> or cast to a delegate type.
    /// </summary>
    public static bool IsNullDelegateLiteral(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return IsNullDelegateLiteral(parenthesized.Expression);
            case CastExpressionSyntax cast:
                return IsNullDelegateLiteral(cast.Expression);
            case PostfixUnaryExpressionSyntax suppressed
                when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                return IsNullDelegateLiteral(suppressed.Operand);
            case LiteralExpressionSyntax literal:
                return literal.IsKind(SyntaxKind.NullLiteralExpression) ||
                       literal.IsKind(SyntaxKind.DefaultLiteralExpression);
            case DefaultExpressionSyntax:
                return true;
            default:
                return false;
        }
    }

    /// <summary>Whether <paramref name="type"/> is a delegate type.</summary>
    public static bool IsDelegate(ITypeSymbol? type) => type is { TypeKind: TypeKind.Delegate };
}
