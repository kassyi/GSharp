namespace Cases;

internal static class A
{
    internal static bool Check(int[] values, int limit)
    {
        var count = 0;
        foreach (var value in values)
        {
            if (value > limit && value % 2 == 0)
            {
                count++;
            }
        }

        return count > 3;
    }

    internal static bool Check(int[] values, int limit, int unused)
    {
        var count = 0;
        foreach (var value in values)
        {
            if (value > limit && value % 2 == 0)
            {
                count++;
            }
        }

        return count > 3;
    }
}
