namespace Cases;

public static class First
{
    public static int Fold(int[] values, int limit)
    {
        var total = 0;
        foreach (var value in values)
        {
            if (value > limit)
            {
                total += Math.Abs(value);
            }
            else
            {
                total -= 1;
            }
        }

        return total;
    }
}

public static class Second
{
    public static int Fold(int[] values, int limit)
    {
        var total = 0;
        foreach (var value in values)
        {
            if (value > limit)
            {
                total += Math.Max(value, 0);
            }
            else
            {
                total -= 1;
            }
        }

        return total;
    }
}
