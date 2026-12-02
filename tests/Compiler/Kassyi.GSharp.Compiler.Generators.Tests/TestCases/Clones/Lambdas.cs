namespace Cases;

public static class First
{
    public static int CountReady(List<Item> items, int limit)
    {
        var count = 0;
        var ready = items.Where(item => item.IsReady && item.Size > limit);
        foreach (var entry in ready)
        {
            count += entry.Size;
        }

        return count;
    }
}

public static class Second
{
    public static int CountReady(List<Item> list, int cap)
    {
        var count = 0;
        var ready = list.Where(candidate => candidate.IsReady && candidate.Size > cap);
        foreach (var element in ready)
        {
            count += element.Size;
        }

        return count;
    }
}
