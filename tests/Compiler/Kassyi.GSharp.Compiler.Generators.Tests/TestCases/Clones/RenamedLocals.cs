namespace Cases;

public static class First
{
    public static int Sum(int[] values, int limit)
    {
        var total = 0;
        foreach (var value in values)
        {
            if (value > limit)
            {
                total += value;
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
    public static int Total(int[] numbers, int ceiling)
    {
        var sum = 0;
        foreach (var number in numbers)
        {
            if (number > ceiling)
            {
                sum += number;
            }
            else
            {
                sum -= 1;
            }
        }

        return sum;
    }
}
