using System.Collections;
using Kassyi.GSharp.Core;

namespace DirectCalleeCases;

// A struct with Add that a generic device function fills with a collection expression: the Add that C# calls is
// Bag<T>.Add, and runs as Bag<int>.Add when the function is built for int
public partial struct Bag<T> : IEnumerable
{
    public int Count;

    [GpuDeviceFunction]
    public void Add(T value) => Count++;

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public static class Callers
{
    [GpuDeviceFunction]
    public static int Fill<T>(T first, T second)
    {
        Bag<T> bag = [first, second];
        return bag.Count;
    }
}
