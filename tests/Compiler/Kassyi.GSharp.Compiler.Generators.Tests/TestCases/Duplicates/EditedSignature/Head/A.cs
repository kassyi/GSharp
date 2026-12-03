namespace Cases;

internal static class A
{
    internal static bool Check(int[] items, int bound)
    {
        var total = 0;
        foreach (var item in items)
        {
            if (item < bound || item % 3 == 1)
            {
                total += 2;
            }
        }

        return total > 5;
    }
}
