namespace Cases;

public static class First
{
    public static int Combine(Box a, Box b, Box c) =>
        Compute(a, b, c, a.Size, b.Size.Value, c.Size.Value.Count, 1, 2, 3, "x", null, default, nameof(a), a.Name);
}

public static class Second
{
    public static int Merge(Box x, Box y, Box z)
    {
        return Compute(x, y, z, x.Size, y.Size.Value, z.Size.Value.Count, 1, 2, 3, "x", null, default, nameof(x), x.Name);
    }
}

public static class Third
{
    public static int Merge(Box x, Box y, Box z)
    {
        return Compute(x, y, z, x.Size, y.Size.Value, z.Size.Value.Count, 1, 2, 3, "x", null, default, nameof(x), x.Name);
    }
}
