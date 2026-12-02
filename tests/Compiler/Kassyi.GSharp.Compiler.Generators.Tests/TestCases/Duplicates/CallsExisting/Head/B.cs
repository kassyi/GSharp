namespace Cases;

internal static class B
{
    internal static bool ResolveUsedTypeCached(int[] values, int limit)
    {
        var found = A.ResolveUsedType(values, limit);
        return found && values.Length > limit && limit > 0;
    }
}
