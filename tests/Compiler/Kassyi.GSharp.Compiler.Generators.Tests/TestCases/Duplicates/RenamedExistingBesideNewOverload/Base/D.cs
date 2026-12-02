namespace Cases;

internal static class D
{
    internal static bool Probe(int[] elements)
    {
        var acc = 0;
        foreach (var element in elements)
        {
            acc += element * element;
            if (acc > 1000)
            {
                return true;
            }
        }

        return acc > 10;
    }
}
