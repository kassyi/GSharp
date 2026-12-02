namespace Cases;

public static class First
{
    public static int Run(int[] values, int limit)
    {
        int Clamp(int value) => value > limit ? limit : value;
        var total = 0;
        foreach (var value in values)
        {
            total += Clamp(value);
            total -= Clamp(value - 1);
        }

        return total;
    }
}

public static class Second
{
    public static int Run(int[] values, int limit)
    {
        int Limit(int value) => value > limit ? limit : value;
        var total = 0;
        foreach (var value in values)
        {
            total += Limit(value);
            total -= Limit(value - 1);
        }

        return total;
    }
}
