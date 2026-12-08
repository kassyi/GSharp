namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Puts the operand of a prefix <c>+</c>, <c>-</c>, <c>++</c> or <c>--</c> in parentheses when it begins with the sign the
/// operator ends in, so that the text of the managed body reads as the two operators it was written as.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] <c>- -q</c> is a negation of a negation, but printed without the space it is the decrement <c>--q</c>, and
/// <c>- --q</c> printed as <c>---q</c> is <c>-- -q</c> (another operand, another value). <c>NormalizeWhitespace</c>
/// separates two tokens only when both are longer than one character and begin alike
/// (<c>SyntaxNormalizer.NeedsSeparator</c> in Roslyn; observed with the Microsoft.CodeAnalysis.CSharp 5.9.0 that
/// Kassyi.GSharp.Compiler.csproj references), which leaves <c>- -</c> and <c>+ +</c> together. The generated text is not
/// edited afterwards (BannedSymbols), so the tree carries the separation: <c>-(-q)</c> and <c>-(--q)</c> mean what the
/// source meant. The native path does the same with a space (<c>OperatorSpacing</c>).
/// </para>
/// </remarks>
internal sealed class AdjacentSignParenthesizer : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node)
    {
        var visited = base.VisitPrefixUnaryExpression(node) as PrefixUnaryExpressionSyntax ?? node;
        var operatorText = visited.OperatorToken.Text;
        // A prefix operator is parsed from a real token, so its text is never empty
        System.Diagnostics.Debug.Assert(operatorText.Length > 0);
        var operand = visited.Operand;
        if (operatorText[operatorText.Length - 1] is not ('+' or '-') ||
            operand is ParenthesizedExpressionSyntax ||
            !BeginsWith(operand, operatorText[operatorText.Length - 1]))
        {
            return visited;
        }

        // <operator>(<operand>)
        return visited.WithOperand(
            SyntaxFactory.ParenthesizedExpression(operand.WithoutTrivia()).WithTriviaFrom(operand)
        );
    }

    private static bool BeginsWith(ExpressionSyntax operand, char sign)
    {
        var text = operand.GetFirstToken().Text;
        return text.Length > 0 && text[0] == sign;
    }
}
