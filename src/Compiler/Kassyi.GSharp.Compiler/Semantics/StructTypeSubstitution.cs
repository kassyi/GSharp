namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Replaces the type parameters of a constructed generic struct, and of the types that contain it, with their type
/// arguments.
/// </summary>
internal static class StructTypeSubstitution
{
    /// <summary>
    /// Substitutes type parameters of <paramref name="currentStruct"/> in <paramref name="typeSymbol"/> with the
    /// concrete type arguments of <paramref name="currentStruct"/>.
    /// </summary>
    internal static ITypeSymbol? SubstituteTypeParameters(ITypeSymbol? typeSymbol, INamedTypeSymbol? currentStruct,
        Compilation? compilation = null)
    {
        if (typeSymbol == null || currentStruct is not { IsGenericType: true } || currentStruct.IsDefinition)
        {
            return typeSymbol;
        }

        return TypeParameterSubstitution.Substitute(typeSymbol, new ContainingTypeArguments(currentStruct),
            compilation);
    }
}
