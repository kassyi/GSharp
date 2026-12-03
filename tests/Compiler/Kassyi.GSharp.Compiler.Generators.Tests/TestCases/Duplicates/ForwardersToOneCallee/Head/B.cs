namespace Cases;

internal static class B
{
    internal static void RegisterUsedType(object type, int owner, int mode)
    {
        Core.RegisterIfApplicable(type, owner, mode, state, true);
    }
}
