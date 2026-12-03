namespace Cases;

internal static class A
{
    internal static bool ResolveUsedType(int[] values, int limit)
    {
        var found = B.ResolveUsedTypeCached(values, limit);
        return found && values.Length > limit && limit > 0;
    }
}
