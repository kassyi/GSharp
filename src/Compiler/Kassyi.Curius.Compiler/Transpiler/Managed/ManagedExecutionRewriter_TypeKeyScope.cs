namespace Kassyi.Curius.Compiler.Transpiler;

internal sealed partial class ManagedExecutionRewriter
{
    // A use of a member of a generic struct that declares SharedMemory<T> (ManagedTypeKeyedMembers), or a creation or a
    // with that runs one, enters the type-key scope of the closed struct (#543):
    //   <context>.EndTypeKeyScope(<context>.BeginTypeKeyScope<<struct>>(), <use>)
    // The argument is evaluated after the scope begins, so the key of the declaration that the use reaches is salted
    private SyntaxNode? WrapTypeKeyedMemberUse(SyntaxNode? node, SyntaxNode? visited, bool byReference)
    {
        if (node is not ExpressionSyntax use || visited is not ExpressionSyntax rewritten ||
            ManagedTypeKeyedMembers.FindScopeStruct(use, semanticModel) is not { } closedStruct)
        {
            return visited;
        }

        var property = ManagedTypeKeyedMembers.GetUsedProperty(use, semanticModel);
        if (byReference != (property is not null && ManagedTypeKeyedMembers.ReturnsReference(property)))
        {
            return visited;
        }

        var value = SyntaxFactory.Argument(rewritten.WithoutTrivia());
        ExpressionSyntax wrapped = property switch
        {
            { ReturnsByRefReadonly: true } => EndTypeKeyScope("EndReadOnlyReferenceTypeKeyScope", closedStruct,
                value.WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.InKeyword))),
            { ReturnsByRef: true } => EndTypeKeyScope("EndReferenceTypeKeyScope", closedStruct,
                value.WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword))),
            { Type: { TypeKind: TypeKind.Pointer or TypeKind.FunctionPointer } pointer } =>
                EndPointerTypeKeyScope(use, pointer, closedStruct, value),
            // A creation spells its type: a target-typed new(...) has no type of its own as an argument, so C# could
            // not infer it (CS0411, #1255)
            null when use is BaseObjectCreationExpressionSyntax or WithExpressionSyntax &&
                      semanticModel.GetTypeSymbol(use) is INamedTypeSymbol created =>
                EndTypeKeyScope(SyntaxFactory.GenericName(SyntaxFactory.Identifier("EndTypeKeyScope"),
                    CreateTypeArgument(created)), closedStruct, value),
            // A collection expression has no type of its own either: the type that it creates is the closed struct
            null when use is CollectionExpressionSyntax =>
                EndTypeKeyScope(SyntaxFactory.GenericName(SyntaxFactory.Identifier("EndTypeKeyScope"),
                    CreateTypeArgument(closedStruct)), closedStruct, value),
            _ => EndTypeKeyScope("EndTypeKeyScope", closedStruct, value)
        };
        return wrapped.WithTriviaFrom(rewritten);
    }

    // A user-defined conversion or an operator true that C# runs on the value of a use enters the type-key scope of its
    // closed struct too (ManagedTypeKeyedMembers.FindOperatorScopes), the conversion and the truth test of the same
    // value from the inside out:
    //   <context>.EndTypeKeyScope<<result>>(<context>.BeginTypeKeyScope<<struct>>(), <use>)
    //   <context>.EndTypeKeyScope<bool>(<context>.BeginTypeKeyScope<<struct>>(), (<use>) ? true : false)
    // C# applies the conversion where the use is passed as the argument, and the operator true to the condition of ?:
    private SyntaxNode? WrapTypeKeyedOperator(SyntaxNode? node, SyntaxNode? visited)
    {
        if (node is not ExpressionSyntax use || visited is not ExpressionSyntax rewritten)
        {
            return visited;
        }

        var scopes = ImmutableArray.CreateBuilder<TypeKeyedOperator>();
        ManagedTypeKeyedMembers.FindOperatorScopes(use, semanticModel, scopes);
        if (scopes.Count == 0)
        {
            return visited;
        }

        var wrapped = rewritten.WithoutTrivia();
        foreach (var scope in scopes)
        {
            wrapped = EndOperator(use, scope, wrapped);
        }

        return wrapped.WithTriviaFrom(visited);
    }

    private ExpressionSyntax EndOperator(ExpressionSyntax use, TypeKeyedOperator scope, ExpressionSyntax value)
    {
        var argument = SyntaxFactory.Argument(value);
        switch (scope.Result)
        {
            case null:
                // (<use>) ? true : false
                var test = SyntaxFactory.ConditionalExpression(SyntaxFactory.ParenthesizedExpression(value),
                    SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression),
                    SyntaxFactory.LiteralExpression(SyntaxKind.FalseLiteralExpression));
                return EndTypeKeyScope(EndTypeKeyScopeOf(SyntaxFactory.PredefinedType(
                    SyntaxFactory.Token(SyntaxKind.BoolKeyword))), scope.Struct, SyntaxFactory.Argument(test));
            // C# takes no pointer as a type argument (CS0306)
            case { TypeKind: TypeKind.Pointer or TypeKind.FunctionPointer } pointer:
                return EndPointerTypeKeyScope(use, pointer, scope.Struct, argument);
            case { } result:
                return EndTypeKeyScope(EndTypeKeyScopeOf(result.ToCsharpTypeSyntax()), scope.Struct, argument);
        }
    }

    private static GenericNameSyntax EndTypeKeyScopeOf(TypeSyntax type) =>
        SyntaxFactory.GenericName(SyntaxFactory.Identifier("EndTypeKeyScope"),
            SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList(type)));

    // (<pointer type>)<context>.EndPointerTypeKeyScope(<begin>, <use>): C# takes no pointer as a type argument
    // (CS0306). A use whose value is dropped is the call alone
    private ExpressionSyntax EndPointerTypeKeyScope(ExpressionSyntax use, ITypeSymbol pointer,
        INamedTypeSymbol closedStruct, ArgumentSyntax value)
    {
        var call = EndTypeKeyScope("EndPointerTypeKeyScope", closedStruct, value);
        return ManagedConditionalAccess.IsValueDropped(use, semanticModel)
            ? call
            : SyntaxFactory.ParenthesizedExpression(SyntaxFactory.CastExpression(pointer.ToCsharpTypeSyntax(), call));
    }

    private static InvocationExpressionSyntax EndTypeKeyScope(string method, INamedTypeSymbol closedStruct,
        ArgumentSyntax value) =>
        EndTypeKeyScope(SyntaxFactory.IdentifierName(method), closedStruct, value);

    // <context>.<method>(<context>.BeginTypeKeyScope<<struct>>(), <value>)
    private static InvocationExpressionSyntax EndTypeKeyScope(SimpleNameSyntax method, INamedTypeSymbol closedStruct,
        ArgumentSyntax value)
    {
        var begin = SyntaxFactory.InvocationExpression(ManagedNames.CreateMemberAccess(
            SyntaxFactory.GenericName(SyntaxFactory.Identifier("BeginTypeKeyScope"),
                CreateTypeArgument(closedStruct))));
        return SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(method),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList<ArgumentSyntax>(
                [SyntaxFactory.Argument(begin), value])));
    }

    private static TypeArgumentListSyntax CreateTypeArgument(INamedTypeSymbol type) =>
        SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList(type.ToCsharpTypeSyntax()));
}
