namespace Kassyi.GSharp.Compiler.Layout;

/// <summary>
/// The transfer plan of a struct that came out as it does for the struct alone, with the structs that planning it met.
/// </summary>
/// <remarks>
/// [WHY] A plan is a function of the struct only until a walk below it meets a struct that is open around it: it is cut
/// there, and what it holds depends on where the walk started. A plan with no such cut is the plan of the struct alone,
/// and it can be used again wherever none of the structs it met is open (<see cref="ConflictsWith"/>), because an open
/// struct is what a walk cuts at. The structs are a set of constructed types compared by value, since Roslyn builds a
/// new symbol for each occurrence of a construction.
/// </remarks>
internal sealed class CachedStructPlan
{
    private readonly INamedTypeSymbol[] _genericStructs;

    public CachedStructPlan(TransferPlan plan, HashSet<INamedTypeSymbol> structs)
    {
        Plan = plan;
        Structs = structs;
        // The cut of a larger construction is by definition, so these are looked at one by one
        _genericStructs = structs
            .AsStackEnumerable()
            .Where(static s => s.IsGenericType)
            .ToArray();
    }

    public TransferPlan Plan { get; }

    /// <summary>The structs that planning the struct met, itself and the ones it was cut at included.</summary>
    public HashSet<INamedTypeSymbol> Structs { get; }

    /// <summary>
    /// Whether a struct of <paramref name="open"/> (the structs open around the one being planned) is one the plan
    /// met, or one that a generic struct of the plan grows out of in the way that stops a walk
    /// (<see cref="GrowingGenericStructs.IsLargerConstructionOf"/>).
    /// </summary>
    public bool ConflictsWith(Dictionary<ITypeSymbol, int> open)
    {
        foreach (var openStruct in open.Keys)
        {
            if (openStruct is not INamedTypeSymbol opened)
            {
                continue;
            }

            if (Structs.Contains(opened))
            {
                return true;
            }

            foreach (var generic in _genericStructs)
            {
                if (GrowingGenericStructs.IsLargerConstructionOf(generic, opened))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
