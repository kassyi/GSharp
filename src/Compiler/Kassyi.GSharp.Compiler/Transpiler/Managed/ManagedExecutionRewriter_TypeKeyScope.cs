namespace Kassyi.GSharp.Compiler.Transpiler;

internal sealed partial class ManagedExecutionRewriter
{
    // A use of a member of a generic struct that declares SharedMemory<T> (ManagedTypeKeyedMembers) enters the type-key
    // scope of the closed struct (#543):
    //   <context>.EndTypeKeyScope(<context>.BeginTypeKeyScope<<struct>>(), <use>)
    // The argument is evaluated after the scope begins, so the key of the declaration that the use reaches is salted
    private SyntaxNode? WrapTypeKeyedMemberUse(SyntaxNode? node, SyntaxNode? visited)
    {
        if (node is not ExpressionSyntax use || visited is not ExpressionSyntax rewritten ||
            ManagedTypeKeyedMembers.FindScopeStruct(use, semanticModel) is not { } closedStruct)
        {
            return visited;
        }

        var begin = CreateBeginTypeKeyScope(closedStruct);
        return SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess("EndTypeKeyScope"),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList<ArgumentSyntax>(
            [
                SyntaxFactory.Argument(begin),
                SyntaxFactory.Argument(rewritten.WithoutTrivia())
            ]))
        ).WithTriviaFrom(rewritten);
    }

    // <context>.BeginTypeKeyScope<<struct>>()
    private static InvocationExpressionSyntax CreateBeginTypeKeyScope(INamedTypeSymbol closedStruct)
    {
        var typeArgs = SyntaxFactory.TypeArgumentList(
            SyntaxFactory.SingletonSeparatedList(closedStruct.ToCsharpTypeSyntax()));
        return SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(
                SyntaxFactory.GenericName(SyntaxFactory.Identifier("BeginTypeKeyScope"), typeArgs)));
    }
}
