#nullable enable

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// Builds <see cref="TheoryData"/> tables from Cartesian products so parameterized tests share one loop shape.
/// </summary>
internal static class TheoryDataProduct
{
    public static TheoryData<T1, T2> Of<T1, T2>(IEnumerable<T1> first, IEnumerable<T2> second)
    {
        var secondItems = second as IReadOnlyList<T2> ?? second.ToArray();
        var data = new TheoryData<T1, T2>();
        foreach (var item1 in first)
        {
            foreach (var item2 in secondItems)
            {
                data.Add(item1, item2);
            }
        }

        return data;
    }

    public static TheoryData<T1, T2, T3> Of<T1, T2, T3>(
        IEnumerable<(T1 First, T2 Second)> pairs,
        IEnumerable<T3> third)
    {
        var thirdItems = third as IReadOnlyList<T3> ?? third.ToArray();
        var data = new TheoryData<T1, T2, T3>();
        foreach (var (item1, item2) in pairs)
        {
            foreach (var item3 in thirdItems)
            {
                data.Add(item1, item2, item3);
            }
        }

        return data;
    }

    public static TheoryData<T1, T2, T3> Of<T1, T2, T3>(
        IEnumerable<T1> first,
        IEnumerable<T2> second,
        Func<T2, IEnumerable<T3>> thirdSelector)
    {
        var secondItems = second as IReadOnlyList<T2> ?? second.ToArray();
        var data = new TheoryData<T1, T2, T3>();
        foreach (var item1 in first)
        {
            foreach (var item2 in secondItems)
            {
                foreach (var item3 in thirdSelector(item2))
                {
                    data.Add(item1, item2, item3);
                }
            }
        }

        return data;
    }
}
