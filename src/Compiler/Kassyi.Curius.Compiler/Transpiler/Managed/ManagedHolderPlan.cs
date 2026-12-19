namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>Where the managed copies of the members of one struct are written.</summary>
internal enum ManagedHolderPlace
{
    /// <summary>Nowhere: generated code cannot name the struct, or the copy of its members cannot be written.</summary>
    Unavailable,

    /// <summary>A top-level class in <see cref="ManagedHolderPlan.Namespace"/>: the struct can be named from any file.</summary>
    TopLevel,

    /// <summary>
    /// A private nested class of the innermost type that contains the struct (a private or protected nested struct,
    /// which only the code of its containers can name); every containing type is <c>partial</c>.
    /// </summary>
    Nested
}

/// <summary>
/// The class that holds the managed copies of the members of one struct (#1073): a static class that Curius writes beside
/// the struct, never into it, so that the struct is neither <c>partial</c> nor changed in its layout, its members or its
/// overloads.
/// </summary>
/// <param name="Place">Where the class goes.</param>
/// <param name="Name">The simple name of the class.</param>
/// <param name="FullName">The <c>global::</c> name that a call writes.</param>
/// <param name="Keywords">The accessibility keywords of the class.</param>
/// <param name="Container">The type that holds the class, for <see cref="ManagedHolderPlace.Nested"/>.</param>
/// <param name="Reason">Why there is no place, as the end of a sentence that starts with "it".</param>
internal readonly record struct ManagedHolderPlan(
    ManagedHolderPlace Place,
    string Name,
    string FullName,
    string Keywords,
    INamedTypeSymbol? Container,
    string? Reason)
{
    /// <summary>The namespace of the top-level holders; it holds nothing else.</summary>
    public const string Namespace = "Kassyi.Curius.Generated.ManagedCopies";

    /// <summary>
    /// The place for the copies of the members of <paramref name="type"/>: a top-level class when the type and every type
    /// around it are public or internal, a nested class when it is private or protected in <c>partial</c> types, and
    /// none for a file-local type, a generic type, or a nested type with a type around it that is not <c>partial</c>.
    /// </summary>
    public static ManagedHolderPlan Of(INamedTypeSymbol type)
    {
        var definition = type.OriginalDefinition;
        var name = GlobalCppNames.Shorten(CuriusInternalNames.ManagedCopy.HolderPrefix,
            CuriusNameEncoding.Encode(GlobalCppNames.GetTypePath(definition)));
        var allPublic = true;
        var nameable = true;
        for (var current = definition; current is not null; current = current.ContainingType)
        {
            if (current.IsFileLocal)
            {
                return Unavailable(name, "it is a file-local type, which generated code cannot name");
            }

            if (current.Arity > 0)
            {
                return Unavailable(name,
                    "it is a generic type, which the managed copy of a struct member does not support yet");
            }

            allPublic &= current.DeclaredAccessibility == Accessibility.Public;
            nameable &= current.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal
                or Accessibility.ProtectedOrInternal;
        }

        if (nameable)
        {
            return new ManagedHolderPlan(ManagedHolderPlace.TopLevel, name,
                $"global::{Namespace}.{name}", allPublic ? "public" : "internal", null, null);
        }

        for (var outer = definition.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            if (!outer.DeclaringSyntaxReferences
                    .AsStackEnumerable()
                    .Any(static reference => reference.GetSyntax() is TypeDeclarationSyntax declaration &&
                                             declaration.Modifiers.Any(SyntaxKind.PartialKeyword)))
            {
                return Unavailable(name,
                    $"it is nested in '{outer.Name}', which is not partial; declare '{outer.Name}' partial");
            }
        }

        // A nested type has a container here: a top-level type is public or internal, hence nameable
        var container = definition.ContainingType;
        return new ManagedHolderPlan(ManagedHolderPlace.Nested, name,
            $"{container.GetFullyQualifiedCsharpName()}.{name}",
            SyntaxFacts.GetText(definition.DeclaredAccessibility), container, null);
    }

    /// <summary>
    /// Whether generated code in the holder of this plan can name <paramref name="symbol"/>: a member that is public or
    /// internal in a type around which the same holds, and for a nested holder also what its container can name.
    /// </summary>
    public bool CanName(ISymbol symbol, Compilation compilation) =>
        Container is { } container
            ? compilation.IsSymbolAccessibleWithin(symbol, container)
            : compilation.IsSymbolAccessibleWithin(symbol, compilation.Assembly);

    private static ManagedHolderPlan Unavailable(string name, string reason) =>
        new(ManagedHolderPlace.Unavailable, name, "", "", null, reason);
}
