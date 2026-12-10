using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>An <c>Add</c> that C# calls for an element of a collection, with no call in the source.</summary>
/// <param name="Add">The method; an extension method in its reduced form.</param>
/// <param name="Argument">
/// The element that is the argument, null for a spread element (each of its items is the argument).
/// </param>
/// <param name="Site">The element, where a diagnostic about the call is reported.</param>
/// <param name="Index">The position of the element among the elements of the collection.</param>
internal readonly record struct ImplicitAddCall(IMethodSymbol Add, ExpressionSyntax? Argument, SyntaxNode Site, int Index);

/// <summary>
/// The <c>Add</c> calls that C# makes for the elements of a collection expression whose target is a struct with
/// <c>Add</c>, and of a collection initializer.
/// </summary>
/// <remarks>
/// [WHY] The calls are in neither the syntax nor, for a collection expression, the operation tree or the control flow
/// graph (<see cref="CollectionExpressionAdds"/>), so each analysis that looks at calls asks here and gives each call the
/// same treatment as a written call of the method. The receiver is a temporary that the creation owns, so what an
/// analysis knows about the receiver of a written call is not needed.
/// </remarks>
internal static class ImplicitAddCalls
{
    /// <summary>
    /// The calls of <paramref name="node"/>: a collection expression (of the compilation of
    /// <paramref name="model"/>) or a collection initializer. Elements that bind to no <c>Add</c> are left out.
    /// </summary>
    public static ImmutableArray<ImplicitAddCall> Of(SyntaxNode node, SemanticModel model)
    {
        var calls = ImmutableArray.CreateBuilder<ImplicitAddCall>();
        switch (node)
        {
            case CollectionExpressionSyntax collection:
                var adds = CollectionExpressionAdds.Find(collection, model);
                for (var i = 0; i < adds.Length; i++)
                {
                    if (adds[i] is { } add)
                    {
                        calls.Add(new ImplicitAddCall(
                            add,
                            (collection.Elements[i] as ExpressionElementSyntax)?.Expression,
                            collection.Elements[i],
                            i));
                    }
                }

                break;
            case InitializerExpressionSyntax initializer when initializer.IsKind(SyntaxKind.CollectionInitializerExpression):
                for (var i = 0; i < initializer.Expressions.Count; i++)
                {
                    var element = initializer.Expressions[i];
                    if (model.GetCollectionInitializerSymbolInfo(element).Symbol is IMethodSymbol add)
                    {
                        calls.Add(new ImplicitAddCall(add, element, element, i));
                    }
                }

                break;
        }

        return calls.ToImmutable();
    }

    /// <summary>
    /// The calls of the collection expression that <paramref name="operation"/> is.
    /// </summary>
    /// <remarks>
    /// [WHY] An operation of a control flow graph has no <see cref="IOperation.SemanticModel"/>, so the model of its
    /// tree is taken from the compilation.
    /// </remarks>
    public static ImmutableArray<ImplicitAddCall> Of(ICollectionExpressionOperation operation, Compilation compilation) =>
        operation.Syntax is CollectionExpressionSyntax collection
            ? Of(collection, compilation.GetCachedSemanticModel(collection.SyntaxTree))
            : [];
}
