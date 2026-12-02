namespace Kassyi.GSharp.Compiler.Backends.Cpp.Support;

/// <summary>
/// The types the C++ writer cannot spell, for which the legacy route reports a diagnostic.
/// </summary>
internal static class IrCppSupportTypes
{
    /// <summary>
    /// The shape of <paramref name="type"/> when the C++ writer cannot spell it on the route of
    /// <paramref name="profile"/> (<c>String</c>, <c>FunctionPointer</c>, <c>TypeParameter</c>, <c>Pointer</c>, and
    /// <c>Delegate</c> where the dialect writes a delegate type as <c>auto</c>); <see langword="null"/> when it can.
    /// </summary>
    /// <remarks>
    /// These are the types for which the legacy route reports a diagnostic while it spells a declaration or a type;
    /// the IR writer reports none, so a body with one of them stays on the legacy route.
    /// </remarks>
    public static string? UnspellableShape(ITypeSymbol type, CppBodyProfile profile)
    {
        if (GpuCodeConstraints.IsString(type))
        {
            return "String";
        }

        if (GpuCodeConstraints.IsFunctionPointer(type))
        {
            return "FunctionPointer";
        }

        if (IsOrContainsTypeParameter(type))
        {
            return "TypeParameter";
        }

        if (type is IPointerTypeSymbol)
        {
            return "Pointer";
        }

        // An auto in the place of a type is no type to declare, to cast to or to make a value of
        return IsOrContainsDeducedDelegate(type, profile.Dialect) ? "Delegate" : null;
    }

    /// <summary>The <c>Type:&lt;shape&gt;</c> answer for an unspellable <paramref name="shape"/>.</summary>
    public static IrSupport Unspelled(string shape) => IrSupport.Unspelled("Type:" + shape);

    private static bool IsOrContainsDeducedDelegate(ITypeSymbol type, ITranspilerDialect dialect) =>
        CppTypeWriter.IsSpelledAsAuto(dialect, type) || type switch
        {
            IArrayTypeSymbol array => IsOrContainsDeducedDelegate(array.ElementType, dialect),
            INamedTypeSymbol named => named.TypeArguments
                .AsStackEnumerable()
                .Any(dialect, static (argument, d) => IsOrContainsDeducedDelegate(argument, d)),
            _ => false
        };

    private static bool IsOrContainsTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => IsOrContainsTypeParameter(array.ElementType),
        IPointerTypeSymbol pointer => IsOrContainsTypeParameter(pointer.PointedAtType),
        INamedTypeSymbol named => named.TypeArguments
            .AsStackEnumerable()
            .Any(static argument => IsOrContainsTypeParameter(argument)),
        _ => false
    };
}
