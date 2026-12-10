using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The <c>Add</c> method that C# binds for each element of a collection expression whose target is a struct with
/// <c>Add</c> (see <see cref="CollectionTargetTypes.IsStructWithAdd"/>).
/// </summary>
/// <remarks>
/// [WHY] Roslyn has no public form of the call: <c>GetCollectionInitializerSymbolInfo</c> answers only for the elements of
/// a collection initializer, <c>ICollectionExpressionOperation</c> carries the elements without their <c>Add</c>, and the
/// control flow graph has no call either. C# binds the elements of a collection expression with the same method as those
/// of <c>new T { e0, e1 }</c> (<c>BindCollectionInitializerElementAddMethod</c>), so the call is found by binding that
/// creation speculatively where the collection expression stands. The creation is built from syntax nodes; parsing text
/// would read <c>{ [x, 1] }</c> as an index initializer.
/// </remarks>
internal static class CollectionExpressionAdds
{
    private const string SpeculativeLocal = "__gsharp_add";

    // [WHY] Every analysis that looks at a call asks for the Adds of the same collection expressions
    private static readonly ConditionalWeakTable<Compilation,
        ConcurrentDictionary<CollectionExpressionSyntax, ImmutableArray<IMethodSymbol?>>> s_found = new();

    /// <summary>
    /// The <c>Add</c> of each element of <paramref name="original"/> (a node of the compilation of
    /// <paramref name="originalModel"/>), in element order; null for an element that binds to none (C# reports it), also
    /// for every element when the collection expression is not a struct with <c>Add</c> or stands where no statement
    /// can be bound. A spread element has the <c>Add</c> that each of its items calls.
    /// </summary>
    public static ImmutableArray<IMethodSymbol?> Find(CollectionExpressionSyntax original, SemanticModel originalModel)
    {
        var found = s_found.GetValue(originalModel.Compilation, static _ => new());
        if (!found.TryGetValue(original, out var adds))
        {
            // Two threads may bind the same node; the answers are equal
            adds = found.GetOrAdd(original, Bind(original, originalModel));
        }

        return adds;
    }

    private static ImmutableArray<IMethodSymbol?> Bind(CollectionExpressionSyntax original, SemanticModel model)
    {
        var none = NoAdds(original.Elements.Count);
        if (!model.Compilation.ContainsSyntaxTree(original.SyntaxTree))
        {
            return none;
        }

        // C# creates the struct and then wraps it in a Nullable: the Add is the one of the struct
        var info = model.GetTypeInfo(original);
        var converted = info.ConvertedType ?? info.Type;
        if (converted is INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T,
                TypeArguments: [var inner]
            })
        {
            converted = inner;
        }

        if (converted is not INamedTypeSymbol type ||
            !CollectionTargetTypes.IsStructWithAdd(type) ||
            original.Elements.Count == 0 ||
            model.GetOperation(original) is not ICollectionExpressionOperation operation ||
            GetIterationType(type, model.Compilation) is not { } iterationType)
        {
            return none;
        }

        var copies = new ExpressionSyntax[original.Elements.Count];
        for (var i = 0; i < copies.Length; i++)
        {
            if (CreateElementCopy(original.Elements[i], operation, i, iterationType, model) is not { } copy)
            {
                return none;
            }

            copies[i] = copy;
        }

        // <T> __gsharp_add = new <T> { <elements> };
        var typeSyntax = type.ToCsharpTypeSyntax();
        var initializer = SyntaxFactory.InitializerExpression(
            SyntaxKind.CollectionInitializerExpression,
            SyntaxFactory.SeparatedList(copies)
        );
        var creation = SyntaxFactory.ObjectCreationExpression(
            typeSyntax,
            SyntaxFactory.ArgumentList(),
            initializer
        );
        var statement = SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(
                typeSyntax,
                SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.VariableDeclarator(SpeculativeLocal)
                        .WithInitializer(SyntaxFactory.EqualsValueClause(creation))
                )
            )
        );

        if (!model.TryGetSpeculativeSemanticModel(original.SpanStart, statement, out var speculative) ||
            statement.DescendantNodes()
                .AsStackEnumerable()
                .OfType<InitializerExpressionSyntax>()
                .FirstOrDefault() is not { } bound)
        {
            return none;
        }

        var adds = ImmutableArray.CreateBuilder<IMethodSymbol?>(copies.Length);
        for (var i = 0; i < copies.Length; i++)
        {
            // A with(...) element (C# 15) is stood for by a default value so that the other elements bind; it has no Add
            adds.Add(original.Elements[i] is ExpressionElementSyntax or SpreadElementSyntax
                ? speculative.GetCollectionInitializerSymbolInfo(bound.Expressions[i]).Symbol as IMethodSymbol
                : null);
        }

        return adds.MoveToImmutable();
    }

    // The semantic model answers the converted type for a default literal and a target-typed new, which no overload
    // of Add would give them
    private static bool IsTargetTyped(ExpressionSyntax expression) =>
        expression.IsKind(SyntaxKind.DefaultLiteralExpression) ||
        expression.IsKind(SyntaxKind.ImplicitObjectCreationExpression);

    private static ImmutableArray<IMethodSymbol?> NoAdds(int count)
    {
        var builder = ImmutableArray.CreateBuilder<IMethodSymbol?>(count);
        for (var i = 0; i < count; i++)
        {
            builder.Add(null);
        }

        return builder.MoveToImmutable();
    }

    // The element as an element of the speculative collection initializer. An element with no type of its own (a nested
    // collection expression, a lambda, null, default, a method group) is typed by the iteration type of the target in C#,
    // not by the overloads of Add, so it is cast to that type; a spread stands for one item of its element type.
    private static ExpressionSyntax? CreateElementCopy(CollectionElementSyntax element,
        ICollectionExpressionOperation operation, int index, ITypeSymbol iterationType, SemanticModel model)
    {
        switch (element)
        {
            case ExpressionElementSyntax { Expression: var expression }:
                var copy = expression.WithoutTrivia();
                return model.GetTypeInfo(expression).Type is null || IsTargetTyped(copy)
                    // (<iteration type>)(<expression>)
                    ? SyntaxFactory.CastExpression(
                        iterationType.ToCsharpTypeSyntax(),
                        SyntaxFactory.ParenthesizedExpression(copy)
                    )
                    : copy;
            case SpreadElementSyntax when operation.Elements[index] is ISpreadOperation { ElementType: { } itemType }:
                // default(<item type>)
                return SyntaxFactory.DefaultExpression(itemType.ToCsharpTypeSyntax());
            default:
                // with(...) and the like: C# 15 forms that G# does not translate
                // default(<iteration type>)
                return SyntaxFactory.DefaultExpression(iterationType.ToCsharpTypeSyntax());
        }
    }

    /// <summary>
    /// The type of the items of <paramref name="type"/> as C# iterates it (the <c>Current</c> of its
    /// <c>GetEnumerator</c>, the <c>T</c> of <c>IEnumerable&lt;T&gt;</c>, otherwise <see cref="object"/>).
    /// </summary>
    public static ITypeSymbol? GetIterationType(INamedTypeSymbol type, Compilation compilation) =>
        CollectionTargetTypes.GetIterationType(type) ??
        (type.AllInterfaces
            .AsStackEnumerable()
            .Any(static candidate => candidate.SpecialType == SpecialType.System_Collections_IEnumerable)
            ? compilation.GetSpecialType(SpecialType.System_Object)
            : null);
}
