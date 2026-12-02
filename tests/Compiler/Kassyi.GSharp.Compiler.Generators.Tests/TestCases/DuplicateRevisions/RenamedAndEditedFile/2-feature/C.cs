namespace Cases;

internal static class C
{
    internal static bool Gather(int[] values, int limit)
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

    internal static bool Count(int[] values)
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

    internal static bool Tally(int[] numbers, int bound)
    {
        var hits = 0;
        foreach (var number in numbers)
        {
            if (number > bound && number % 2 == 0)
            {
                hits++;
            }
        }

        return hits > 3;
    }
}
