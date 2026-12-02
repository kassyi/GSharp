namespace Cases;

internal static class A
{
    internal static void RegisterUsedStruct(object typeSymbol, int owner, int mode)
    {
        Core.RegisterIfApplicable(typeSymbol, owner, mode, state, true);
    }
}
