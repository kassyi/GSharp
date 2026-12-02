namespace Cases;

public static class First
{
    public static Result Convert(Kind kind)
    {
        return Map(kind switch
        {
            Kind.Small => 1,
            Kind.Medium => 2,
            Kind.Large => 3,
            Kind.Huge => 4,
            _ => 0,
        });
    }
}

public static class Second
{
    public static Result Translate(Kind input)
    {
        return Map(input switch
        {
            Kind.Small => 1,
            Kind.Medium => 2,
            Kind.Large => 3,
            Kind.Huge => 4,
            _ => 0,
        });
    }
}
