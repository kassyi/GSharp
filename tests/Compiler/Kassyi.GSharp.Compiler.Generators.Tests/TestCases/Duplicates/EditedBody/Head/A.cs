namespace Cases;

internal static class A
{
    internal static bool Check(int[] values, int limit)
    {
        var total = 0;
        foreach (var item in values)
        {
            if (item < limit || item % 3 == 1)
            {
                total += 2;
            }
        }

        return total > 5;
    }
}
