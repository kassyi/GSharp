using System;
using System.Runtime.InteropServices;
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

    // The value has no type of its own (null and constants of a conditional or a switch expression): C# gives it the type
    // of the target, and so must the helper that stores it
    [GpuKernel]
    public static void NullableConditionalKernel(Span<int?> s, int[] a)
    {
        int t = ThreadIndex.X;
        s[t] = Warp.ShuffleXorSync(0xFFFFFFFFu, a[t], 1) > 0 ? null : 1;
    }

    [GpuKernel]
    public static void NullableSwitchKernel(Span<int?> s, int[] a)
    {
        int t = ThreadIndex.X;
        s[t] = Warp.ShuffleXorSync(0xFFFFFFFFu, a[t], 1) switch { 0 => null, _ => 1 };
    }

    // A switch expression of constants has the natural type int and converts to the target as a constant: C# accepts it,
    // and the helper that stores the value must not infer its type from the value
    [GpuKernel]
    public static void ShortSwitchKernel(Span<short> s, int[] a)
    {
        int t = ThreadIndex.X;
        s[t] = Warp.ShuffleXorSync(0xFFFFFFFFu, a[t], 1) switch { 0 => 1, _ => 2 };
    }

    [GpuKernel]
    public static void ByteSwitchKernel(Span<byte> s, int[] a)
    {
        int t = ThreadIndex.X;
        s[t] = Warp.ShuffleXorSync(0xFFFFFFFFu, a[t], 1) switch { 0 => 1, _ => 2 };
    }

    // The value converts to the target: a long from an int
    [GpuKernel]
    public static void WideningKernel(Span<long> s, int[] a)
    {
        int t = ThreadIndex.X;
        s[t] = Warp.ShuffleXorSync(0xFFFFFFFFu, a[t], 1);
    }

    // A reference parameter (ref, out, in) has the range of its one element; a scalar passed by value has none
    [GpuKernel]
    public static void OutScalarKernel(out int x, int[] a)
    {
        int t = ThreadIndex.X;
        x = 1;
        a[t] = x;
    }

    [GpuKernel]
    public static void InScalarKernel(in int x, int[] a)
    {
        int t = ThreadIndex.X;
        a[t] = x;
    }

    // Called with a and in a[0], x refers into the copy of a that the launch makes for the group. The barrier gives the
    // kernel a stack form
    [GpuKernel]
    public static void InAliasKernel([In] int[] a, in int x, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = a[t];
        Gpu.SyncThreads();
        output[t] += x;
    }

    // The three ways to pass a user struct by reference that the kernel may read: each has the range of its one element
    [GpuKernel]
    public static void RefStructKernel(ref Cell c, int[] a)
    {
        int t = ThreadIndex.X;
        a[t] = c.Value;
    }

    [GpuKernel]
    public static void InStructKernel(in Cell c, int[] a)
    {
        int t = ThreadIndex.X;
        a[t] = c.Value;
    }

    [GpuKernel]
    public static void RefReadOnlyStructKernel(ref readonly Cell c, int[] a)
    {
        int t = ThreadIndex.X;
        a[t] = c.Value;
    }

    [GpuKernel]
    public static void ValueScalarKernel(int x, int[] a)
    {
        int t = ThreadIndex.X;
        a[t] = x;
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
