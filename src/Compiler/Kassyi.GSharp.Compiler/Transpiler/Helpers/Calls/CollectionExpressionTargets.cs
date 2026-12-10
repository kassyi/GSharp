namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.Calls;

/// <summary>The classification of a collection expression by its target type.</summary>
/// <param name="Kind">How the collection expression is written.</param>
/// <param name="Type">The target type, without <see cref="Nullable{T}"/>; null when <paramref name="Kind"/> is unresolved.</param>
/// <param name="IsNullable">Whether the target is <c>Nullable&lt;Type&gt;</c> (C# creates the value, then wraps it).</param>
internal readonly record struct CollectionExpressionTarget(
    CollectionExpressionTargetKind Kind, ITypeSymbol? Type, bool IsNullable);

/// <summary>
/// Decides, from the type a collection expression is converted to, which of the writing forms it takes. The one place
/// that tells the forms apart: the transpiler, <see cref="StackArrayClassifier"/> and the diagnostic rules ask it.
/// </summary>
internal static class CollectionExpressionTargets
{
    /// <summary>
    /// Classifies <paramref name="node"/>. A node of a lowered tree is looked up on the node of the user's source it
    /// came from.
    /// </summary>
    public static CollectionExpressionTarget Classify(CollectionExpressionSyntax node, SemanticModel model) =>
        Classify(ConvertedType(node, model));

    /// <summary>Classifies a collection expression converted to <paramref name="converted"/>.</summary>
    public static CollectionExpressionTarget Classify(ITypeSymbol? converted)
    {
        if (converted is null or IErrorTypeSymbol)
        {
            return new CollectionExpressionTarget(CollectionExpressionTargetKind.Unresolved, null, false);
        }

        // C# creates the struct and then wraps it: the kind is the one of the struct
        var type = converted;
        var isNullable = false;
        if (converted is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var inner] })
        {
            type = inner;
            isNullable = true;
        }

        return new CollectionExpressionTarget(KindOf(type), type, isNullable);
    }

    private static CollectionExpressionTargetKind KindOf(ITypeSymbol type)
    {
        if (InitializationSyntaxExtractor.TryGetArrayElementType(type, out _, out _))
        {
            return CollectionExpressionTargetKind.Storage;
        }

        if (type.IsReferenceType)
        {
            return CollectionExpressionTargetKind.HeapObject;
        }

        if (CollectionBuilderMethod.Find(type) is not null)
        {
            return CollectionExpressionTargetKind.Builder;
        }

        if (CollectionBuilderMethod.TryGetDeclaration(type, out _, out _))
        {
            return CollectionExpressionTargetKind.BuilderWithArguments;
        }

        return CollectionTargetTypes.IsStructWithAdd(type)
            ? CollectionExpressionTargetKind.AddCalls
            : CollectionExpressionTargetKind.TypeParameter;
    }

    /// <summary>
    /// The type that the value of <paramref name="node"/> is converted to, looked up on the node of the user's source
    /// for a lowered node; null when the node is not in the compilation.
    /// </summary>
    public static ITypeSymbol? ConvertedType(SyntaxNode node, SemanticModel model)
    {
        if (!model.TryGetOriginalNode(node, out var original, out var originalModel) ||
            !model.Compilation.ContainsSyntaxTree(original.SyntaxTree))
        {
            return null;
        }

        var info = originalModel.GetTypeInfo(original);
        return info.ConvertedType ?? info.Type;
    }
}
