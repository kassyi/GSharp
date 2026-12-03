using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Layout;

public struct Box<T> where T : struct
{
    public T Item;
}

// Creates a larger construction of a generic struct with a constant type argument: Fin<int> creates Fin<Box<int>>,
// which creates itself; the set of constructions is finite
public struct Fin<T> where T : struct
{
    public int N;

    public Fin(int n)
    {
        N = n > 0 ? new Fin<Box<int>>(n - 1).N + 1 : 0;
    }
}

public static partial class FiniteGrowthKernels
{
    [GpuKernel]
    public static void FiniteGrowthKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        data[tid] = new Fin<int>(tid).N;
    }
}
