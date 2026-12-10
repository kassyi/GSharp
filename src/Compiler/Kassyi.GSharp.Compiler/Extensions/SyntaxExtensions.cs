namespace Kassyi.GSharp.Compiler.Extensions;

internal static class SyntaxExtensions
{
#pragma warning disable RS1034 // Prefer 'IsKind' for checking syntax kinds (We are implementing IsKind itself)

    // --------------------------------------------------------
    // SyntaxToken IsKind Overloads (Zero Allocation)
    // --------------------------------------------------------

    public static bool IsKind(this SyntaxToken token, SyntaxKind kind1, SyntaxKind kind2)
    {
        var tokenKind = token.Kind();
        return tokenKind == kind1 || tokenKind == kind2;
    }

    public static bool IsKind(this SyntaxToken token, SyntaxKind kind1, SyntaxKind kind2, SyntaxKind kind3)
    {
        var tokenKind = token.Kind();
        return tokenKind == kind1 || tokenKind == kind2 || tokenKind == kind3;
    }

    // --------------------------------------------------------
    // SyntaxNode IsKind Overloads (Zero Allocation)
    // --------------------------------------------------------

    public static bool IsKind(this SyntaxNode node, SyntaxKind kind1, SyntaxKind kind2)
    {
        var nodeKind = node.Kind();
        return nodeKind == kind1 || nodeKind == kind2;
    }

    public static bool IsKind(this SyntaxNode node, SyntaxKind kind1, SyntaxKind kind2, SyntaxKind kind3)
    {
        var nodeKind = node.Kind();
        return nodeKind == kind1 || nodeKind == kind2 || nodeKind == kind3;
    }

#pragma warning restore RS1034

    /// <summary>
    /// Strips outer <see cref="ParenthesizedExpressionSyntax"/> wrappers from <paramref name="expression"/>.
    /// </summary>
    public static ExpressionSyntax UnwrapParentheses(this ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }

    /// <summary>
    /// Strips outer parentheses and null-forgiving operators (<c>x!</c>) from <paramref name="expression"/>, the
    /// wrappers that change neither the value nor the type of what they enclose.
    /// </summary>
    public static ExpressionSyntax UnwrapParenthesesAndNullForgiving(this ExpressionSyntax expression)
    {
        while (true)
        {
            expression = expression.UnwrapParentheses();
            if (expression is not PostfixUnaryExpressionSyntax postfix ||
                !postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression))
            {
                return expression;
            }

            expression = postfix.Operand;
        }
    }
}
