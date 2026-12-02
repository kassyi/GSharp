using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public struct Wrap<T> where T : struct
{
    public T Inner;
}

public struct Deep<T> where T : struct
{
    public int N;

    public Deep(int n)
    {
        N = n;
        if (n > 0)
        {
            N += new Deep<Wrap<T>>(n - 1).N;
        }
    }
}

public static partial class GenericExpansionKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void PolyKernel(int[] d)
    {
        d[0] = new Deep<int>(d[1]).N;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void SecondPolyKernel(int[] d)
    {
        d[2] = new Deep<int>(d[3]).N;
    }
}
