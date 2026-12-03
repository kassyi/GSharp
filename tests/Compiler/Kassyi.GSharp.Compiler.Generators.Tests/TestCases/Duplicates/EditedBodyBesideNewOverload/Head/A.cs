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

    internal static bool Check(int[] values)
    {
        var sum = 0;
        foreach (var number in values)
        {
            sum += number * number;
            if (sum > 1000)
            {
                return true;
            }
        }

        return sum > 10;
    }
}
