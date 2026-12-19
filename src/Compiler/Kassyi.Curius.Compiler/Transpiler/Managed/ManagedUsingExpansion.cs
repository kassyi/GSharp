namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The managed form of a <c>using</c> whose <c>Dispose</c> the managed path routes to the copy in the holder class of its
/// struct (<see cref="ManagedMemberRoutes"/>). C# defines <c>using (T x = e) S</c> as <c>{ T x = e; try S finally {
/// x.Dispose(); } }</c>; the managed form writes the same, with the call of <c>Dispose</c> replaced by the call of the
/// copy.
/// </summary>
/// <remarks>
/// A <c>using</c> without a routed <c>Dispose</c> is not expanded: it stays as the user wrote it, and the generated file
/// of a kernel without such a <c>using</c> does not change.
/// </remarks>
internal static class ManagedUsingExpansion
{
    /// <summary>
    /// <c>{ &lt;type&gt; &lt;variable&gt;; try &lt;body&gt; finally { &lt;holder&gt;.&lt;copy&gt;(ref &lt;variable&gt;); } }</c>:
    /// the resource declared as a local of its own, disposed after <paramref name="body"/> however it ends (an exception,
    /// <c>return</c>, <c>break</c>, <c>continue</c> or <c>goto</c> that leaves it).
    /// </summary>
    public static BlockSyntax Guard(TypeSyntax type, VariableDeclaratorSyntax declarator, StatementSyntax body,
        in ManagedMemberRoute route)
    {
        var declaration = SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(
                type.WithoutTrivia(),
                SyntaxFactory.SingletonSeparatedList(declarator.WithoutTrivia())
            )
        );
        var cleanup = SyntaxFactory.Block(
            SyntaxFactory.ExpressionStatement(
                CallCopy(route, SyntaxFactory.IdentifierName(declarator.Identifier.ValueText))
            )
        );
        return SyntaxFactory.Block(
            declaration,
            SyntaxFactory.TryStatement(
                body as BlockSyntax ?? SyntaxFactory.Block(body),
                default,
                SyntaxFactory.FinallyClause(cleanup)
            )
        );
    }

    /// <summary><c>&lt;holder&gt;.&lt;copy&gt;(ref &lt;target&gt;)</c>, or <c>in</c> for a readonly member.</summary>
    public static InvocationExpressionSyntax CallCopy(in ManagedMemberRoute route, ExpressionSyntax target) =>
        SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression($"{route.HolderName}.{route.GeneratedName}"),
            SyntaxFactory.ArgumentList(
                SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.Argument(target).WithRefKindKeyword(
                        SyntaxFactory.Token(route.IsReadOnly ? SyntaxKind.InKeyword : SyntaxKind.RefKeyword))
                )
            )
        );
}
