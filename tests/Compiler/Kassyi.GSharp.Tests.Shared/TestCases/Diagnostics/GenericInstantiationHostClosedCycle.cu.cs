using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public struct ClosedWrap<T> where T : struct
{
    public T Inner;
}

// The emitted constructor of ClosedStart<T> creates ClosedLeaf<T> and ClosedLeaf<ClosedWrap<T>>: two finite
// constructions. Only a method that no device code calls, ClosedLeaf<T>.Host, creates ClosedStart<T> again, which would
// close a cycle of type parameters
public struct ClosedLeaf<T> where T : struct
{
    public int N;

    public ClosedLeaf(int n)
    {
        N = n;
    }

    public int Host(int n) => n > 0 ? new ClosedStart<T>(n - 1).N : 0;
}

public struct ClosedStart<T> where T : struct
{
    public int N;

    public ClosedStart(int n)
    {
        N = new ClosedLeaf<T>(n).N + new ClosedLeaf<ClosedWrap<T>>(n).N;
    }
}

public static partial class GenericHostClosedCycleKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void HostClosedKernel(int[] d)
    {
        d[0] = new ClosedStart<int>(d[1]).N;
    }
}
