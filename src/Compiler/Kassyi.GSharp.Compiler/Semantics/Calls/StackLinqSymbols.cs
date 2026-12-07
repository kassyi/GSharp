namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Identifies symbols declared in the zero-allocation StackLinq namespace (<c>Kassyi.ZeroAlloc.Linq</c>).
/// </summary>
internal static class StackLinqSymbols
{
    /// <summary>Whether <paramref name="symbol"/> is declared in <c>Kassyi.ZeroAlloc.Linq</c>.</summary>
    public static bool IsStackLinqMethod(IMethodSymbol symbol) => IsStackLinqNamespace(symbol.ContainingNamespace);

    /// <summary>Whether <paramref name="type"/> is declared in <c>Kassyi.ZeroAlloc.Linq</c>.</summary>
    public static bool IsStackLinqType(ITypeSymbol? type) => IsStackLinqNamespace(type?.ContainingNamespace);

    /// <summary>
    /// Whether <paramref name="ns"/> is <c>Kassyi.ZeroAlloc.Linq</c> under the global namespace (not a namespace of the
    /// same name nested in another one).
    /// </summary>
    public static bool IsStackLinqNamespace(INamespaceSymbol? ns) =>
        ns is
        {
            Name: "Linq",
            ContainingNamespace:
            {
                Name: "ZeroAlloc",
                ContainingNamespace: { Name: "Kassyi", ContainingNamespace.IsGlobalNamespace: true }
            }
        };
}
