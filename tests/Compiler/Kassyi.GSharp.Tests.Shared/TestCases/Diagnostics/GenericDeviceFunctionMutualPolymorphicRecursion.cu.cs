using Kassyi.GSharp.Core;

public struct W<T> where T : unmanaged { public T Inner; }

[SkipSnapshotConsistency("Analyzer test input; the diagnostics are the subject")]
public static partial class MutualPolymorphicRecursion
{
    [GpuDeviceFunction]
    public static int Ping<T>(int n) where T : unmanaged => n > 0 ? Pong<W<T>>(n - 1) + 1 : 0;

    [GpuDeviceFunction]
    public static int Pong<U>(int n) where U : unmanaged => n > 0 ? Ping<U>(n - 1) + 1 : 0;

    [GpuKernel]
    public static void Kernel(int[] xs)
    {
        int tid = ThreadIndex.X;
        xs[tid] = Ping<int>(xs[tid]);
    }
}
