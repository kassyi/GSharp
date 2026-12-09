using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Turns a read or an assignment of an indexer of a struct that G# emits into a call of its accessor function:
/// <c>s[1]</c> becomes <c>s.__gsharp_mb_get_Item(1)</c> and <c>s[1] = v;</c> becomes <c>s.__gsharp_mb_set_Item(1, v)</c>.
/// </summary>
/// <remarks>
/// [WHY] C++ has no <c>operator[]</c> on the emitted struct, and a name for each accessor keeps two indexers whose
/// accessors take the same C++ parameter types apart (<c>this[int] { set; }</c> and <c>this[int, int] { get; }</c>
/// both take <c>(int, int)</c> as functions of one name). Indexers of the same accessor name are told apart by the order
/// of their declaration (<c>_o0</c>, <c>_o1</c>), never by C++ overload resolution: the call that C# bound is the call
/// that runs. A property is <see cref="PropertyAccessorCall"/>.
/// </remarks>
internal static class IndexerAccessorCall
{
    /// <summary>
    /// Whether <paramref name="symbol"/> is an indexer of a struct that <paramref name="dialect"/> writes under its
    /// encoded name, whether or not G# can write its accessors (<see cref="HasAccessorFunctions"/>).
    /// </summary>
    public static bool IsStructIndexer(ISymbol? symbol, ITranspilerDialect dialect) =>
        symbol is IPropertySymbol { IsIndexer: true, IsStatic: false, ContainingType: { TypeKind: TypeKind.Struct } type } &&
        !type.HasAttribute(KnownAttributes.InlineArray) &&
        EmittedUserTypes.IsEncodedUserType(type, dialect);

    /// <summary>
    /// Whether the accessors of <paramref name="indexer"/> are emitted as member functions of its struct: a value
    /// indexer with no <c>params</c> parameter. A <c>ref</c> returning indexer and a <c>params</c> one are reported at
    /// their uses (<see cref="GetUnsupportedReason"/>).
    /// </summary>
    public static bool HasAccessorFunctions(IPropertySymbol indexer) =>
        indexer is { IsIndexer: true, IsStatic: false, IsImplicitlyDeclared: false, RefKind: RefKind.None } &&
        GetUnsupportedReason(indexer) == null;

    /// <summary>
    /// The GSH0003 text for the use of <paramref name="indexer"/> that G# does not write, or <see langword="null"/>
    /// when it writes it.
    /// </summary>
    public static string? GetUnsupportedReason(IPropertySymbol indexer)
    {
        if (indexer.RefKind != RefKind.None)
        {
            return GpuCodeConstraints.RefReturningIndexer;
        }

        foreach (var parameter in indexer.Parameters)
        {
            if (parameter.IsParams)
            {
                return GpuCodeConstraints.ParamsIndexer;
            }

            if (parameter.RefKind != RefKind.None)
            {
                return GpuCodeConstraints.ByReferenceIndexerParameter;
            }
        }

        return null;
    }

    /// <summary>
    /// The struct type of the copy that <paramref name="access"/> calls the getter of <paramref name="indexer"/> on, or
    /// <see langword="null"/> when it calls on the receiver itself: the getter may change its receiver and C# reads the
    /// receiver as a readonly variable (<see cref="PropertyAccessorCall.PlanCopyType"/> for a property).
    /// </summary>
    public static INamedTypeSymbol? PlanCopyType(SyntaxNode access, IPropertySymbol indexer, SemanticModel model,
        INamedTypeSymbol? currentStruct) =>
        !PropertyAccessorCall.IsAssignmentTarget(access) &&
        !PropertyAccessorCall.IsConstGetter(indexer, model.Compilation) &&
        model.GetSafeOperation(access) is IPropertyReferenceOperation { Instance: { } receiver } &&
        ReadOnlyReceivers.IsReadOnlyVariable(receiver)
            ? PropertyAccessorCall.CopyTypeOf(indexer, currentStruct, model.Compilation)
            : null;

    /// <summary>
    /// The name of the accessor member function: the metadata name of the accessor (<c>get_Item</c>, or
    /// <c>get_&lt;Name&gt;</c> under <c>[IndexerName]</c>), with the ordinal of the indexer among those of the struct
    /// that have the same accessor name when there are several.
    /// </summary>
    public static string GetAccessorName(IMethodSymbol accessor)
    {
        var ordinal = GetOverloadOrdinal(accessor);
        return ordinal < 0 ? accessor.Name : accessor.Name + "_o" + ordinal;
    }

    // The position of the indexer of the accessor among the indexers of its struct that have an accessor of the same
    // name, in declaration order; -1 when it is the only one
    private static int GetOverloadOrdinal(IMethodSymbol accessor)
    {
        if (accessor.AssociatedSymbol is not IPropertySymbol { ContainingType: { } type } indexer)
        {
            return -1;
        }

        var accessorName = accessor.Name;
        var sameName = 0;
        var position = 0;
        foreach (var member in type.GetMembers())
        {
            if (member is not IPropertySymbol { IsIndexer: true, IsStatic: false } other ||
                (other.GetMethod?.Name != accessorName && other.SetMethod?.Name != accessorName))
            {
                continue;
            }

            if (SymbolEqualityComparer.Default.Equals(other, indexer))
            {
                position = sameName;
            }

            sameName++;
        }

        return sameName > 1 ? position : -1;
    }
}
