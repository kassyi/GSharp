namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The callees of a method by their summaries (<see cref="FieldAttachment"/>): whether one may detach the fields of the
/// method, and the aliases they make in the structs it passes them by ref.
/// </summary>
internal static class AttachedCallees
{
    // Whether a callee may detach the fields: a primary constructor, a function without a body that may store memory,
    // or one whose summary detaches them (or is not known yet, a recursion cycle)
    public static bool CalleesDetach(UniformityValueReader reader, HashSet<IMethodSymbol> callees,
        MemoryHoldingTypes types, ref bool storesStructs)
    {
        foreach (var method in callees)
        {
            if (method.IsPrimaryConstructor())
            {
                return true;
            }

            if (!reader.TryGetSummarizedCallee(method, out var callee, out var declaration))
            {
                if (PassThroughFunctions.IsPassThrough(types, method))
                {
                    continue;
                }

                return true;
            }

            var summary = reader.GetCalleeSummary(callee, declaration, default);
            if (summary.MemoryAtExit.IsDefault || summary.RepointsFields)
            {
                return true;
            }

            storesStructs |= summary.StoresStructs;
        }

        return false;
    }

    // The aliases callees make in the structs passed them by ref: kept for a struct the method holds, passed on for one
    // a ref parameter reaches; a struct elsewhere detaches the fields
    public static bool RefCallsDetach(UniformityValueReader reader,
        ImmutableArray<(IMethodSymbol Callee, AliasRoot Root, ITypeSymbol Type)>.Builder refCalls,
        ImmutableArray<FieldAlias>.Builder held, ImmutableArray<FieldAlias>.Builder exported)
    {
        foreach (var (method, root, _) in refCalls)
        {
            if (!TryGetAttachedSummary(reader, method, out var summary) || summary.FieldAliases.IsDefaultOrEmpty)
            {
                continue;
            }

            switch (root)
            {
                case AliasRoot.Held:
                    AddDistinct(held, summary.FieldAliases);
                    break;
                case AliasRoot.RefParameter:
                    AddDistinct(exported, summary.FieldAliases);
                    break;
                default:
                    return true;
            }
        }

        return false;
    }

    private static void AddDistinct(ImmutableArray<FieldAlias>.Builder aliases, ImmutableArray<FieldAlias> added)
    {
        foreach (var alias in added)
        {
            if (!aliases.Contains(alias))
            {
                aliases.Add(alias);
            }
        }
    }

    // The summary of a callee with a body that keeps its fields apart
    public static bool TryGetAttachedSummary(UniformityValueReader reader, IMethodSymbol method,
        out CalleeVariance summary)
    {
        summary = default;
        if (!reader.TryGetSummarizedCallee(method, out var callee, out var declaration))
        {
            return false;
        }

        summary = reader.GetCalleeSummary(callee, declaration, default);
        return !summary.MemoryAtExit.IsDefault && !summary.RepointsFields;
    }
}
