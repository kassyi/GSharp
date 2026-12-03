namespace Cases;

internal static class A
{
    internal static bool HasMarker(int[] values, int limit)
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

    internal static bool ContainsMarker(int[] values, int limit)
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
