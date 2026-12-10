using static Kassyi.GSharp.Compiler.Analysis.MemoryOperations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Which types hold memory (<see cref="FieldAttachment"/>): bare memory, or a struct that holds it in a field.
/// </summary>
internal sealed class MemoryHoldingTypes
{
    // Whether a struct type holds memory in a field, by type; a construction met again on the way down is searched once
    private readonly Dictionary<ITypeSymbol, bool> _holdsMemory = new(SymbolEqualityComparer.Default);

    private readonly HashSet<ITypeSymbol> _path = new(SymbolEqualityComparer.Default);

    // Bare memory: an array, span, SharedMemory<T>, pointer, or a type parameter that may be one (an unmanaged one
    // holds no managed array)
    public static bool IsBare(ITypeSymbol? type) =>
        IsMemoryType(type) || type is IPointerTypeSymbol ||
        type is ITypeParameterSymbol { HasUnmanagedTypeConstraint: false };

    /// <summary>Whether a value of <paramref name="type"/> is bare memory or a struct that holds it.</summary>
    public bool HoldsMemory(ITypeSymbol? type)
    {
        if (IsBare(type))
        {
            return true;
        }

        if (type is not INamedTypeSymbol { IsValueType: true, SpecialType: SpecialType.None, TypeKind: TypeKind.Struct }
            named)
        {
            return false;
        }

        if (_holdsMemory.TryGetValue(named, out var holds))
        {
            return holds;
        }

        if (GrowingGenericStructs.IsLargerConstruction(named, _path) || !_path.Add(named))
        {
            return false;
        }

        foreach (var member in named.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field && HoldsMemory(field.Type))
            {
                holds = true;
                break;
            }
        }

        _path.Remove(named);
        _holdsMemory[named] = holds;
        return holds;
    }
}
