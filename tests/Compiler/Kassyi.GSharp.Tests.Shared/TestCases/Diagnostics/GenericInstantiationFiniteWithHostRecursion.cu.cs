using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public struct FiniteBox<T> where T : struct
{
    public T Item;
}

public struct FiniteWrap<T> where T : struct
{
    public T Inner;
}

// The device constructor creates HostRecursiveGrower<FiniteBox<int>>, a finite set; only a method that no device code
// calls recurses with a larger type argument
public struct HostRecursiveGrower<T> where T : struct
{
    public int N;

    public HostRecursiveGrower(int n)
    {
        N = n > 0 ? new HostRecursiveGrower<FiniteBox<int>>(n - 1).N + 1 : 0;
    }

    public int HostOnly(int n) => n > 0 ? new HostRecursiveGrower<FiniteWrap<T>>(n - 1).HostOnly(n - 1) : 0;
}

public static partial class GenericFiniteWithHostRecursionKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void FiniteDeviceKernel(int[] d)
    {
        d[0] = new HostRecursiveGrower<int>(d[1]).N;
    }
}
