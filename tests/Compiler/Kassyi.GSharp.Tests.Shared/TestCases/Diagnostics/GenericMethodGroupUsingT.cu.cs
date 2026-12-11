using System;
using Kassyi.GSharp.Core;

[SkipSnapshotConsistency("Analyzer test input; the diagnostics are the subject")]
public static partial class GenericMethodGroupUsingT
{
    [GpuDeviceFunction]
    public static int CompareGeneric<T>(T a, T b) where T : unmanaged => a.GetHashCode() - b.GetHashCode();

    [GpuKernel]
    public static void Kernel(int[] r)
    {
        Span<int> s = stackalloc int[4];
        s.Sort(CompareGeneric<int>);
        r[0] = s[0];
    }
}
