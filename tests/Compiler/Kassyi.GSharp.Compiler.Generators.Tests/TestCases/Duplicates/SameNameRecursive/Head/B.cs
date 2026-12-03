namespace Cases;

internal static class B
{
    internal static int Walk(int[] values, int depth)
    {
        if (depth > values.Length)
        {
            return 0;
        }

        var sum = 0;
        foreach (var value in values)
        {
            sum += value;
        }

        return sum + Walk(values, depth + 1);
    }
}
