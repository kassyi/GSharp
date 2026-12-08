using Kassyi.GSharp.Core;

public struct W<T> where T : unmanaged { public T Inner; }

[SkipSnapshotConsistency("Analyzer test input; the diagnostics are the subject")]
public static partial class PolymorphicRecursionBarrier
{
    [GpuDeviceFunction]
    public static int Depth<T>(int n) where T : unmanaged
    {
        Gpu.SyncThreads();
        return n > 0 ? Depth<W<T>>(n - 1) + 1 : 0;
    }

    [GpuKernel]
    public static void Kernel(int[] xs)
    {
        int tid = ThreadIndex.X;
        xs[tid] = Depth<int>(xs[tid]);
    }
}
