namespace Cases;

public static class First
{
    public static int Scale(int[] values, int limit)
    {
        var total = 0;
        foreach (var value in values)
        {
            if (value > limit)
            {
                total += value * 2;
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
    public static int Scale(int[] values, int limit)
    {
        var total = 0;
        foreach (var value in values)
        {
            if (value > limit)
            {
                total += value * 3;
            }
            else
            {
                total -= 1;
            }
        }

        return total;
    }
}
