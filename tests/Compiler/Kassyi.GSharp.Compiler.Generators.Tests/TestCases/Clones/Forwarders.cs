namespace Cases;

public static class First
{
    public static int Combine(int a, int b, int c) =>
        Compute(a, b, c, a + b, b + c, a + c, a * b, b * c, a * c, 1, 2, 3, a - b, b - c);
}

public static class Second
{
    public static int Merge(int x, int y, int z)
    {
        return Compute(x, y, z, x + y, y + z, x + z, x * y, y * z, x * z, 1, 2, 3, x - y, y - z);
    }
}

public static class Third
{
    public static int Merge(int x, int y, int z)
    {
        return Compute(x, y, z, x + y, y + z, x + z, x * y, y * z, x * z, 1, 2, 3, x - y, y - z);
    }
}
