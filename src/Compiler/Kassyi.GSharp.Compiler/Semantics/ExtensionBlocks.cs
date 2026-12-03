namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Maps the members of a C# 14 <c>extension(...)</c> block to the class that holds them in emitted code.
/// </summary>
/// <remarks>
/// A block has no name (its <see cref="ISymbol.Name"/> is empty) and exists only in the declaration: C# compiles each
/// of its members to a static method of the class around it, with the receiver of an instance member as the first
/// parameter (<see cref="IMethodSymbol.AssociatedExtensionImplementation"/>). Every name that the generator derives from
/// the type of a member therefore names that class, and every name derived from the member names its implementation, so
/// that the member shares the overload ordinals of the methods and the other blocks of the class.
/// </remarks>
internal static class ExtensionBlocks
{
    /// <summary>Whether <paramref name="type"/> is an extension block.</summary>
    public static bool IsExtensionBlock(INamedTypeSymbol? type) => type is { TypeKind: TypeKind.Extension };

    /// <summary>
    /// The type that holds <paramref name="type"/> in emitted code: the class around an extension block (the closest
    /// one when blocks were nested), <paramref name="type"/> itself otherwise.
    /// </summary>
    public static INamedTypeSymbol GetHostType(INamedTypeSymbol type)
    {
        while (IsExtensionBlock(type) && type.ContainingType is { } outer)
        {
            type = outer;
        }

        return type;
    }

    /// <summary>
    /// The type that holds <paramref name="method"/> in emitted code: <see cref="GetHostType(INamedTypeSymbol)"/> of its
    /// containing type.
    /// </summary>
    public static INamedTypeSymbol GetHostType(IMethodSymbol method) => GetHostType(method.ContainingType);

    /// <summary>
    /// The name of the type that holds <paramref name="member"/> in emitted code, for the text of a diagnostic; empty for
    /// a symbol without a containing type.
    /// </summary>
    public static string GetHostTypeName(ISymbol member) =>
        member.ContainingType is { } type ? GetHostType(type).Name : string.Empty;

    /// <summary>
    /// The namespaces of the classes whose extension block members the GPU methods of <paramref name="type"/> call, which
    /// the generated file imports: the copy of a body is written into a file that has none of the user's
    /// <c>using</c> directives, and C# finds a block member (<c>int.Twice(x)</c>) only through the namespace of its
    /// class. Empty when no such call is in another namespace than the one around the generated code.
    /// </summary>
    /// <remarks>
    /// A reduced call of a classic extension method is written as a static call of its class instead
    /// (<c>ManagedNameQualifier</c>); a block member has no such form that binds as the user's call did (the static form
    /// also sees the methods of the class and of the other blocks).
    /// </remarks>
    public static EquatableArray<string> GetCalledNamespaces(INamedTypeSymbol type, Compilation compilation)
    {
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var member in type.GetMembers())
        {
            if (member is not IMethodSymbol method || !GpuExecutionSpace.IsGpuFunction(method))
            {
                continue;
            }

            foreach (var reference in method.DeclaringSyntaxReferences)
            {
                if (!compilation.ContainsSyntaxTree(reference.SyntaxTree))
                {
                    continue;
                }

                var model = compilation.GetCachedSemanticModel(reference.SyntaxTree);
                foreach (var node in reference.GetSyntax().DescendantNodes())
                {
                    if (node is InvocationExpressionSyntax call &&
                        model.GetSymbol(call) is IMethodSymbol { ContainingType: { } block } &&
                        IsExtensionBlock(block) &&
                        !GetHostType(block).ContainingNamespace.IsGlobalNamespace)
                    {
                        namespaces.Add(GetHostType(block).ContainingNamespace.GetCsharpNamespaceName());
                    }
                }
            }
        }

        return namespaces.Count == 0
            ? default
            : ImmutableArray.CreateRange(namespaces).AsEquatableArray();
    }

    /// <summary>
    /// The method that C# compiles <paramref name="method"/> to: its implementation in the class around the block when it
    /// is a member of an extension block, <paramref name="method"/> itself otherwise.
    /// </summary>
    public static IMethodSymbol GetImplementation(IMethodSymbol method) =>
        method.AssociatedExtensionImplementation ?? method;
}
