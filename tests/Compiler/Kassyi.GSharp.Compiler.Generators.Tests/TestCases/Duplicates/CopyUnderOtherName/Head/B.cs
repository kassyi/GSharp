namespace Cases;

internal static class B
{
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
