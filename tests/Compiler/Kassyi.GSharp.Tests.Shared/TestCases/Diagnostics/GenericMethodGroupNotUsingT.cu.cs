using System;
using Kassyi.GSharp.Core;

[SkipSnapshotConsistency("Analyzer test input; the diagnostics are the subject")]
public static partial class GenericMethodGroupNotUsingT
{
    [GpuDeviceFunction]
    public static int Descending<T>(int a, int b) => b - a;

    [GpuKernel]
    public static void Kernel(int[] r)
    {
        Span<int> s = stackalloc int[4];
        s.Sort(Descending<int>);
        r[0] = s[0];
    }
}
