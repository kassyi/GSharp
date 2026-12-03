namespace Cases;

public static class First
{
    public static int Measure(string text, int limit)
    {
        var total = 0;
        foreach (var part in text.Split(','))
        {
            if (part.Length > limit)
            {
                total += part.Length;
            }
        }

        return total;
    }
}

public static class Second
{
    public static int Measure(string text, int limit)
    {
        var total = 0;
        foreach (var part in text.Split(','))
        {
            if (part.Count > limit)
            {
                total += part.Count;
            }
        }

        return total;
    }
}
