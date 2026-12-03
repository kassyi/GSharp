namespace Cases;

public static class First
{
    public static bool IsPositive(int value)
    {
        return value > 0 && value < 100;
    }
}

public static class Second
{
    public static bool InRange(int number)
    {
        return number > 0 && number < 100;
    }
}
