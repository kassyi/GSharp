namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Replaces the type parameters of a constructed generic struct, and of the types that contain it, with their type
/// arguments.
/// </summary>
internal static class StructTypeSubstitution
{
    /// <summary>
    /// Substitutes the type parameters of <paramref name="currentStruct"/> and of the types that contain it in
    /// <paramref name="typeSymbol"/> with their type arguments.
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
