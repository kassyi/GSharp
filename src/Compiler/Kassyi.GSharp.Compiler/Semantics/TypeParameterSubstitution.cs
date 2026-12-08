namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>The type argument that stands for a type parameter, as one substitution reads it.</summary>
/// <remarks>Implemented by structs and passed as a generic constraint, so that no lookup is boxed.</remarks>
internal interface ITypeArgumentLookup
{
    /// <summary>
    /// The argument for <paramref name="parameterDefinition"/> (the <c>OriginalDefinition</c> of a type parameter),
    /// or <see langword="false"/> when the substitution leaves it as it is.
    /// </summary>
    bool TryGet(ITypeParameterSymbol parameterDefinition, [NotNullWhen(true)] out ITypeSymbol? argument);
}

/// <summary>A lookup over a dictionary keyed by the <c>OriginalDefinition</c> of each type parameter.</summary>
internal readonly struct DictionaryTypeArguments(IReadOnlyDictionary<ITypeParameterSymbol, ITypeSymbol> map)
    : ITypeArgumentLookup
{
    public bool TryGet(ITypeParameterSymbol parameterDefinition, [NotNullWhen(true)] out ITypeSymbol? argument)
    {
        if (map.TryGetValue(parameterDefinition, out var found))
        {
            argument = found;
            return true;
        }

        argument = null;
        return false;
    }
}

/// <summary>
/// A lookup over the type arguments of one constructed type and of the types that contain it: the type parameter
/// <c>T</c> of <c>Outer&lt;T&gt;</c> is <c>int</c> for <c>Outer&lt;int&gt;.Inner</c>.
/// </summary>
internal readonly struct ContainingTypeArguments(INamedTypeSymbol type) : ITypeArgumentLookup
{
    public bool TryGet(ITypeParameterSymbol parameterDefinition, [NotNullWhen(true)] out ITypeSymbol? argument)
    {
        for (var level = type; level != null; level = level.ContainingType)
        {
            var parameters = level.OriginalDefinition.TypeParameters;
            for (var i = 0; i < parameters.Length && i < level.TypeArguments.Length; i++)
            {
                if (parameters[i].IsEqualTo(parameterDefinition))
                {
                    argument = level.TypeArguments[i];
                    return true;
                }
            }
        }

        argument = null;
        return false;
    }
}

/// <summary>
/// Replaces type parameters inside a type, the one place that decides how a nested generic type is rebuilt.
/// </summary>
/// <remarks>
/// A nested type is rebuilt as Roslyn's <c>AbstractTypeMap</c> does: from <c>ConstructedFrom</c>, which keeps the
/// construction of the containing type, with the containing type substituted first and the nested definition read
/// from the substituted container when that changed. Starting from <c>OriginalDefinition</c> instead would turn
/// <c>Outer&lt;int&gt;.Inner&lt;T&gt;</c> into <c>Outer&lt;TO&gt;.Inner&lt;string&gt;</c>. A type that nothing changes
/// is returned as the same reference, which callers rely on to ask whether a type depends on a type parameter.
/// Function pointers and dynamic types are returned as they are.
/// </remarks>
internal static class TypeParameterSubstitution
{
    /// <summary>
    /// <paramref name="type"/> with the type parameters that <paramref name="lookup"/> knows replaced; itself when
    /// none occurs in it.
    /// </summary>
    /// <param name="type">The type to read.</param>
    /// <param name="lookup">The arguments by type parameter.</param>
    /// <param name="compilation">
    /// Creates the arrays and pointers that change. When <see langword="null"/>, an array or a pointer is returned as
    /// it is.
    /// </param>
    public static ITypeSymbol Substitute<TLookup>(ITypeSymbol type, in TLookup lookup, Compilation? compilation)
        where TLookup : struct, ITypeArgumentLookup
    {
        switch (type)
        {
            case ITypeParameterSymbol parameter:
                return lookup.TryGet(parameter.OriginalDefinition, out var argument) ? argument : type;
            case IArrayTypeSymbol array when compilation != null:
                var element = Substitute(array.ElementType, in lookup, compilation);
                return ReferenceEquals(element, array.ElementType)
                    ? type
                    : compilation.CreateArrayTypeSymbol(element, array.Rank);
            case IPointerTypeSymbol pointer when compilation != null:
                var pointed = Substitute(pointer.PointedAtType, in lookup, compilation);
                return ReferenceEquals(pointed, pointer.PointedAtType)
                    ? type
                    : compilation.CreatePointerTypeSymbol(pointed);
            case INamedTypeSymbol named:
                return SubstituteNamed(named, in lookup, compilation);
            default:
                return type;
        }
    }

    /// <summary>The named type form of <see cref="Substitute{TLookup}"/>.</summary>
    public static INamedTypeSymbol SubstituteNamed<TLookup>(INamedTypeSymbol named, in TLookup lookup,
        Compilation? compilation) where TLookup : struct, ITypeArgumentLookup
    {
        // A type without any type argument (the ones of its containing types included) has nothing to replace
        if (!named.IsGenericType || named.IsUnboundGenericType)
        {
            return named;
        }

        var declaration = SubstituteDeclaration(named, in lookup, compilation);
        var arguments = named.TypeArguments;
        ITypeSymbol[]? substituted = null;
        for (var i = 0; i < arguments.Length; i++)
        {
            var argument = Substitute(arguments[i], in lookup, compilation);
            if (substituted == null)
            {
                if (ReferenceEquals(argument, arguments[i]))
                {
                    continue;
                }

                substituted = new ITypeSymbol[arguments.Length];
                for (var j = 0; j < i; j++)
                {
                    substituted[j] = arguments[j];
                }
            }

            substituted[i] = argument;
        }

        if (substituted == null && declaration == null)
        {
            return named;
        }

        declaration ??= named.ConstructedFrom;
        return named.Arity == 0 ? declaration : declaration.Construct(substituted ?? ToArray(arguments));
    }

    /// <summary>
    /// The member of <paramref name="constructed"/>, a construction of the same generic type as
    /// <paramref name="member"/>'s, that <paramref name="member"/> stands for; a part of a partial method is read
    /// as its definition part. <see langword="null"/> when there is none.
    /// </summary>
    public static ISymbol? FindCorrespondingMember(INamedTypeSymbol constructed, ISymbol member)
    {
        var definition = member.OriginalDefinition is IMethodSymbol { PartialDefinitionPart: { } part }
            ? part
            : member.OriginalDefinition;
        return constructed.GetMembers(definition.Name)
            .AsStackEnumerable()
            .FirstOrDefault(definition, static (m, d) => m.OriginalDefinition.IsEqualTo(d));
    }

    // The generic declaration of named with its own type arguments still open (its ConstructedFrom), read in the
    // containing type as the lookup substitutes it; null when the containing type does not change (the caller then
    // keeps named.ConstructedFrom)
    private static INamedTypeSymbol? SubstituteDeclaration<TLookup>(INamedTypeSymbol named, in TLookup lookup,
        Compilation? compilation) where TLookup : struct, ITypeArgumentLookup
    {
        if (named.ContainingType is not { } container)
        {
            return null;
        }

        var newContainer = SubstituteNamed(container, in lookup, compilation);
        if (ReferenceEquals(newContainer, container))
        {
            return null;
        }

        // No such member (a container that has lost it): the caller keeps the declaration it had
        return newContainer.GetTypeMembers(named.Name, named.Arity)
            .AsStackEnumerable()
            .FirstOrDefault(named.OriginalDefinition, static (t, d) => t.OriginalDefinition.IsEqualTo(d));
    }

    private static ITypeSymbol[] ToArray(ImmutableArray<ITypeSymbol> types)
    {
        var copy = new ITypeSymbol[types.Length];
        types.CopyTo(copy);
        return copy;
    }
}
