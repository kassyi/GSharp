namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Formats Roslyn symbols and namespaces into safe, collision-free C++ identifiers and fully-qualified names.
/// </summary>
internal static class CppNameFormatter
{
    /// <summary>
    /// Appends the C++ name of a type without its template arguments: the encoded global name when
    /// <paramref name="tryGetUserTypeName"/> returns one, and the legacy <c>A_B_C</c> spelling that the prelude uses
    /// for other types (<c>System_Nullable</c>, shared memory).
    /// </summary>
    public static ref readonly SourceWriter AppendFullyQualifiedCppName(
        this in SourceWriter writer,
        ISymbol symbol,
        Func<INamedTypeSymbol, string?>? tryGetUserTypeName)
    {
        if (symbol is INamedTypeSymbol type && tryGetUserTypeName?.Invoke(type) is { } userTypeName)
        {
            writer.Append(userTypeName);
            return ref writer;
        }

        return ref writer.AppendLegacyQualifiedName(symbol);
    }

    /// <summary>
    /// Returns the name used in the <c>#ifndef</c> guard of an emitted struct. The guard covers the definition, so the
    /// template arguments are not part of it. <paramref name="suffix"/> names another guard of the same struct
    /// (<c>_BODIES</c>, the bodies of a struct of a cycle).
    /// </summary>
    public static string GetIncludeGuardName(
        INamedTypeSymbol structSymbol,
        Func<INamedTypeSymbol, string?>? tryGetUserTypeName,
        string suffix = "")
    {
        using var writer = new SourceWriter();
        writer.Append("__GSHARP_STRUCT_")
            .AppendFullyQualifiedCppName(structSymbol, tryGetUserTypeName)
            .Append(suffix)
            .Append("__");
        return writer.ToString();
    }

    private static ref readonly SourceWriter AppendLegacyQualifiedName(this in SourceWriter writer, ISymbol symbol)
    {
        if (symbol is INamespaceSymbol { IsGlobalNamespace: true })
        {
            return ref writer;
        }

        if (symbol.ContainingSymbol is { } parent and not INamespaceSymbol { IsGlobalNamespace: true })
        {
            writer.AppendLegacyQualifiedName(parent);
            writer.Append('_');
        }

        writer.Append(symbol.Name);
        return ref writer;
    }

    /// <summary>
    /// Whether <paramref name="c"/> can appear in a C++ identifier that G# writes: an ASCII letter, a digit or
    /// <c>_</c>. Used to find a name in generated text as a whole word.
    /// </summary>
    public static bool IsIdentifierChar(char c) =>
        c is '_' or (>= '0' and <= '9') or (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');
}
