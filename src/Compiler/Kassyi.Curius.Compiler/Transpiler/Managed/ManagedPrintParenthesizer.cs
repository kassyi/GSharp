namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Adjusts the parentheses of a managed body just before it is printed, so that the text reads as the tree it was
/// printed from: puts the operand of a prefix <c>+</c>, <c>-</c>, <c>++</c> or <c>--</c> in parentheses when it
/// begins with the sign the operator ends in, and takes the parentheses off a name that a postfix operator follows.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] <c>- -q</c> is a negation of a negation, but printed without the space it is the decrement <c>--q</c>, and
/// <c>- --q</c> printed as <c>---q</c> is <c>-- -q</c> (another operand, another value). <c>NormalizeWhitespace</c>
/// separates two tokens only when both are longer than one character and begin alike
/// (<c>SyntaxNormalizer.NeedsSeparator</c> in Roslyn; observed with the Microsoft.CodeAnalysis.CSharp 5.9.0 that
/// Kassyi.Curius.Compiler.csproj references), which leaves <c>- -</c> and <c>+ +</c> together. The generated text
/// is not edited afterwards (BannedSymbols), so the tree carries the separation: <c>-(-q)</c> and <c>-(--q)</c>
/// mean what the source meant. The native path does the same with a space (<c>OperatorSpacing</c>).
/// </para>
/// <para>
/// [WHY] The lowering puts a temporary name where a call was, which leaves <c>(temp)!</c> and
/// <c>(temp) with { ... }</c> in the tree. The C# compiler reads the printed <c>(name)</c> followed by <c>!</c> or
/// an identifier as the start of a cast (<c>LanguageParser.ScanCast</c> and <c>CanFollowCast</c> in Roslyn), so
/// <c>(temp)!</c> is the cast of <c>!x</c> and <c>(temp) with</c> is a cast of a name <c>with</c>. Text the user
/// wrote was read by Roslyn once and has no such parentheses; only a tree that a rewrite built can. A name is a
/// primary expression, so the parentheses of a name carry no meaning where a postfix operator, a call, an element
/// access, a member access or <c>with</c> follows, and the table of those parents is closed: anywhere else (the
/// left operand of a binary operator: <c>(a) &lt; b &gt; (c)</c> without parentheses is the call of a generic
/// method) they stay.
/// </para>
/// </remarks>
internal sealed class ManagedPrintParenthesizer : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node)
    {
        var visited = base.VisitPrefixUnaryExpression(node) as PrefixUnaryExpressionSyntax ?? node;
        // The sign that the operator ends in; the other prefix operators (!, ~, &, *, ^) end in no sign
        var sign = visited.OperatorToken.Kind() switch
        {
            SyntaxKind.PlusToken or SyntaxKind.PlusPlusToken => '+',
            SyntaxKind.MinusToken or SyntaxKind.MinusMinusToken => '-',
            _ => '\0'
        };
        var operand = visited.Operand;
        if (sign == '\0' || operand is ParenthesizedExpressionSyntax || !BeginsWith(operand, sign))
        {
            return visited;
        }

        // <operator>(<operand>)
        return visited.WithOperand(
            SyntaxFactory.ParenthesizedExpression(operand.WithoutTrivia()).WithTriviaFrom(operand)
        );
    }

    public override SyntaxNode? VisitParenthesizedExpression(ParenthesizedExpressionSyntax node)
    {
        var visited = base.VisitParenthesizedExpression(node) as ParenthesizedExpressionSyntax ?? node;
        if (!IsName(visited.Expression) || !IsPostfixReceiver(node))
        {
            return visited;
        }

        // The parentheses go, their trivia stay
        var leading = visited.OpenParenToken.LeadingTrivia
            .AddRange(visited.OpenParenToken.TrailingTrivia)
            .AddRange(visited.Expression.GetLeadingTrivia());
        var trailing = visited.Expression.GetTrailingTrivia()
            .AddRange(visited.CloseParenToken.LeadingTrivia)
            .AddRange(visited.CloseParenToken.TrailingTrivia);
        return visited.Expression.WithLeadingTrivia(leading).WithTrailingTrivia(trailing);
    }

    private static bool BeginsWith(ExpressionSyntax operand, char sign)
    {
        var text = operand.GetFirstToken().Text;
        return text.Length > 0 && text[0] == sign;
    }

    // The closed table of the parents: the operand of a postfix operator (!, ++, --), the callee of a call, the
    // receiver of an element access or a member access, the receiver of with. Any other parent (and a node without
    // one) keeps its parentheses. An argument is wrapped in its Argument node, so it is not a receiver
    private static bool IsPostfixReceiver(ParenthesizedExpressionSyntax node) =>
        node.Parent switch
        {
            PostfixUnaryExpressionSyntax postfix => postfix.Operand == node,
            InvocationExpressionSyntax invocation => invocation.Expression == node,
            ElementAccessExpressionSyntax element => element.Expression == node,
            MemberAccessExpressionSyntax member => member.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                member.Expression == node,
            WithExpressionSyntax with => with.Expression == node,
            _ => false,
        };

    // A name, or names joined with ".": a, a<T>, global::a, a.b.c
    private static bool IsName(ExpressionSyntax expression) =>
        expression switch
        {
            IdentifierNameSyntax or GenericNameSyntax or AliasQualifiedNameSyntax => true,
            MemberAccessExpressionSyntax member => member.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                IsName(member.Expression) &&
                member.Name is IdentifierNameSyntax or GenericNameSyntax,
            _ => false,
        };
}
