namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>The <c>extern alias</c> directives that apply to the declarations of a type.</summary>
internal static class ExternAliasDirectives
{
    /// <summary>
    /// The names of the <c>extern alias</c> directives in force in the declarations of <paramref name="type"/>: those of
    /// the files and of the namespace declarations that contain them, in ordinal order without duplicates.
    /// </summary>
    /// <remarks>
    /// [WHY] A generated managed file copies the user's code, in which <c>Alias::Type</c> of an extern alias stays as
    /// written (<see cref="Transpiler.Managed.ManagedNameQualifier.QualifyAliasName"/>); the file needs the same
    /// directive (CS0432). Only the directives of the declarations of the class are copied: the directive of another
    /// file could name an alias that collides with a name of the namespace of the class.
    /// </remarks>
    public static EquatableArray<string> GetNamesInScope(INamedTypeSymbol type)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            for (var node = reference.GetSyntax().Parent; node != null; node = node.Parent)
            {
                var externs = node switch
                {
                    CompilationUnitSyntax unit => unit.Externs,
                    BaseNamespaceDeclarationSyntax declaration => declaration.Externs,
                    _ => default
                };
                externs
                    .AsStackEnumerable()
                    .Select(static directive => directive.Identifier.ValueText)
                    .AddTo(names);
            }
        }

        return names.Count == 0
            ? default
            : ImmutableArray.CreateRange(names).AsEquatableArray();
    }
}
