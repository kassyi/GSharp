using Kassyi.GSharp.Core;

public struct W<T> where T : unmanaged { public T Inner; }

public partial struct PolymorphicMember<T> where T : unmanaged
{
    [GpuDeviceFunction]
    public static int Depth(int n) => n > 0 ? PolymorphicMember<W<T>>.Depth(n - 1) + 1 : 0;
}

[SkipSnapshotConsistency("Analyzer test input; the diagnostics are the subject")]
public static partial class PolymorphicMemberKernels
{
    [GpuKernel]
    public static void Kernel(int[] xs)
    {
        int tid = ThreadIndex.X;
        xs[tid] = PolymorphicMember<int>.Depth(xs[tid]);
    }
}
