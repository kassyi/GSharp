namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Facts about the type that a collection expression is converted to, for the code that reads them below the
/// transpiler: the analyses and the diagnostic rules need them as much as the transpiler does.
/// </summary>
internal static class CollectionTargetTypes
{
    private const string GetEnumeratorName = WellKnownMemberNames.GetEnumeratorMethodName;

    private const string CurrentName = WellKnownMemberNames.CurrentPropertyName;

    /// <summary>
    /// The builder type and method name that <c>[CollectionBuilder(typeof(Builder), "Create")]</c> names on
    /// <paramref name="type"/>, or false when the type has no such attribute.
    /// </summary>
    public static bool TryGetBuilderDeclaration(ITypeSymbol type, [NotNullWhen(true)] out INamedTypeSymbol? builderType,
        [NotNullWhen(true)] out string? methodName)
    {
        if (type.OriginalDefinition.GetAttribute(KnownAttributes.CollectionBuilder) is
            {
                ConstructorArguments: [{ Value: INamedTypeSymbol builder }, { Value: string name }]
            })
        {
            builderType = builder;
            methodName = name;
            return true;
        }

        builderType = null;
        methodName = null;
        return false;
    }

    /// <summary>
    /// Whether a collection expression converted to <paramref name="type"/> (without <see cref="Nullable{T}"/>) is
    /// written as a creation of the struct and a call of its <c>Add</c> for each element: a value type that is neither
    /// an array or span storage nor a <c>[CollectionBuilder]</c> type.
    /// </summary>
    public static bool IsStructWithAdd(ITypeSymbol type) =>
        type.IsValueType &&
        !InitializationSyntaxExtractor.TryGetArrayElementType(type, out _, out _) &&
        !TryGetBuilderDeclaration(type, out _, out _);

    /// <summary>
    /// The type of <c>Current</c> of the <c>GetEnumerator()</c> that <c>foreach</c> would call, or the <c>T</c> of
    /// <c>IEnumerable&lt;T&gt;</c>; null when neither exists.
    /// </summary>
    public static ITypeSymbol? GetIterationType(INamedTypeSymbol type)
    {
        var getEnumerator = type.GetMembers(GetEnumeratorName)
            .AsStackEnumerable()
            .FirstOrDefault(static member => member is IMethodSymbol { IsStatic: false, Parameters.Length: 0 });
        if (getEnumerator is IMethodSymbol { ReturnType: var enumerator })
        {
            return enumerator.GetMembers(CurrentName)
                .AsStackEnumerable()
                .FirstOrDefault(static member => member is IPropertySymbol) is IPropertySymbol current
                ? current.Type
                : null;
        }

        return type.AllInterfaces
            .AsStackEnumerable()
            .FirstOrDefault(static candidate =>
                candidate.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
            ) is { TypeArguments: [var element] }
            ? element
            : null;
    }
}
