using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public struct G<T> where T : struct
{
    public T V;
    public int N;

    public G(int n)
    {
        V = new T();
        N = n + 1;
    }
}

public struct W<U> where U : struct
{
    public int A;

    public W()
    {
        A = new G<W<W<U>>>(0).N;
    }
}

public static partial class GenericExpansionThroughNewKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ThroughNewKernel(int[] d)
    {
        d[0] = new W<int>().A;
    }
}
