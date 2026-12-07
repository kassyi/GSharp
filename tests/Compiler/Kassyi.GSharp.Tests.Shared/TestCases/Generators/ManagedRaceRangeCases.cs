using System;
using System.Threading;
using Kassyi.GSharp.Core;

namespace ManagedRaceRangeGeneratorCases;

public struct Holder
{
    public int[] Data;
    public float[] Weights;
    public int Count;
}

public struct Cell
{
    public int Value;
    public volatile int Flag;
    public int Prop { get; set; }
}

[SkipSnapshotConsistency("Input for ManagedRaceRangeGeneratorTests")]
public static partial class RangeKernels
{
    [GpuKernel]
    public static void ArgumentsKernel(int[] a, Span<float> s, ReadOnlySpan<byte> r, ref int total, Holder h)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        a[t] = h.Data[t] + r[t];
        s[t] = total + h.Weights[t];
    }

    // The plan has an automatic result that is not an argument: the ranges still go with their parameters
    [GpuKernel]
    public static int ReturningKernel(int[] a, Span<int> s)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        return a[t] + s[t];
    }

    [GpuKernel]
    public static void RefArrayKernel(ref int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        output[t] = a[t];
    }

    [GpuKernel]
    public static void ScalarOnlyKernel(int n, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = n;
    }

    [GpuKernel]
    public static void BarrierKernel(int[] a, Span<int> s)
    {
        int t = ThreadIndex.X;
        a[t] = t;
        Gpu.SyncThreads();
        s[t] = a[(t + 1) % 32];
    }

    [GpuKernel]
    public static void MarkedSitesKernel(Cell[] cells, int[] a)
    {
        int t = ThreadIndex.X;
        cells[t].Prop = t;
        cells[t].Flag = 1;
        a[t] = Volatile.Read(ref a[t + 1]);
        Volatile.Write(ref a[t], 3);
        a[t] = cells[t].Value;
    }

    [GpuKernel]
    public static void WaitingAssignmentKernel(Span<int> s, int[] a)
    {
        int t = ThreadIndex.X;
        s[t] = Warp.ShuffleXorSync(0xFFFFFFFFu, a[t], 1);
        s[t + 1] = a[t];
        a[t] = Warp.ShuffleXorSync(0xFFFFFFFFu, a[t], 1);
    }
}
