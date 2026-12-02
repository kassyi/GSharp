namespace Cases;

public static class First
{
    public static int Sum(Box[] boxes, int limit)
    {
        var total = 0;
        foreach (var box in boxes)
        {
            if (box.total > limit)
            {
                total += box.total;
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
    public static int Sum(Box[] boxes, int limit)
    {
        var sum = 0;
        foreach (var box in boxes)
        {
            if (box.sum > limit)
            {
                sum += box.sum;
            }
            else
            {
                sum -= 1;
            }
        }

        return sum;
    }
}
