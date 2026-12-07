#nullable enable
using System;
using System.Threading;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>An element of the struct arrays of <see cref="ManagedRaceEntryKernels"/>.</summary>
public struct RaceEntryPair
{
    public int X;
    public RaceEntryInner Y;
}

/// <summary>The struct inside <see cref="RaceEntryPair"/>.</summary>
public struct RaceEntryInner
{
    public int Z;
}

/// <summary>An element of the arrays of the accessor kernels of <see cref="ManagedRaceEntryKernels"/>.</summary>
public partial struct RaceEntryBox
{
    public int Value;

    public int Count { get; set; }

    public int? Tag { get; set; }

    public int Hits;

    // Changes the instance it runs on
    public int NextHit
    {
        get
        {
            Hits++;
            return Hits;
        }
    }

    // Not readonly: a call on a readonly location works on a copy of it
    [GpuDeviceFunction]
    public int Touch() => Value;
}

/// <summary>
/// Kernels of one block of 32 threads whose accesses the managed path reports to the race entries
/// (<see cref="ManagedRaceEntryTests"/>): each thread makes a number of accesses that the test computes by hand.
/// </summary>
[SkipSnapshotConsistency("Counted by ManagedRaceEntryTests, which runs the managed path")]
public static partial class ManagedRaceEntryKernels
{
    // a[i] += b[i]: a read and a write of a[i], a read of b[i]
    [GpuKernel]
    public static void AddElementsKernel(int[] a, int[] b)
    {
        int i = ThreadIndex.X;
        a[i] += b[i];
    }

    // s[i] = b[i]: a write through a span, a read of b[i]
    [GpuKernel]
    public static void CopyThroughSpanKernel(int[] a, int[] b)
    {
        int i = ThreadIndex.X;
        Span<int> s = a;
        s[i] = b[i];
    }

    // shared[i] = i, a barrier, output[i] = shared[(i + 1) % 32]: two writes and a read; the barrier gives the kernel a
    // state machine (or a stack form)
    [GpuKernel]
    public static void ExchangeThroughSharedMemoryKernel(int[] output)
    {
        var shared = new SharedMemory<int>(32);
        int i = ThreadIndex.X;
        shared[i] = i;
        Gpu.SyncThreads();
        output[i] = shared[(i + 1) % 32];
    }

    // p[i].X = i (a write of a field) and p[i].Y.Z += 1 (a read and a write of a field of a field)
    [GpuKernel]
    public static void FieldsOfElementsKernel(RaceEntryPair[] p)
    {
        int i = ThreadIndex.X;
        p[i].X = i;
        p[i].Y.Z += 1;
    }

    // r = r + 1 through a ref local: a read and a write; the ref initializer reports nothing
    [GpuKernel]
    public static void RefLocalKernel(int[] a)
    {
        int i = ThreadIndex.X;
        ref int r = ref a[i];
        r = r + 1;
    }

    // A ref conditional names the location of the branch it takes: one write, then one read and one write of that
    // element, the even threads in a and the odd ones in b
    [GpuKernel]
    public static void RefConditionalKernel(int[] a, int[] b)
    {
        int i = ThreadIndex.X;
        bool even = (i & 1) == 0;
        (even ? ref a[i] : ref b[i]) = i;
        (even ? ref a[i] : ref b[i]) += 1;
    }

    // a[i] ??= 7: the element is read by every thread and written only by the threads whose element is null
    [GpuKernel]
    public static void CoalesceKernel(int?[] a)
    {
        int i = ThreadIndex.X;
        a[i] ??= 7;
    }

    // An accessor reports nothing itself: b[i].Count = i writes the element as a whole, b[i].Count += 1 reads and writes it
    [GpuKernel]
    public static void PropertyKernel(RaceEntryBox[] b)
    {
        int i = ThreadIndex.X;
        b[i].Count = i;
        b[i].Count += 1;
    }

    // Touch is not readonly, so C# copies s[i] to call it: the copy reads the element, and Touch reads its field of the
    // copy
    [GpuKernel]
    public static void ReadOnlyCopyKernel(RaceEntryBox[] b, int[] o)
    {
        int i = ThreadIndex.X;
        ReadOnlySpan<RaceEntryBox> s = b;
        o[i] = s[i].Touch();
    }

    // The setter of Tag runs only for the elements whose Tag is null: the whole element is read by every thread and written
    // by those
    [GpuKernel]
    public static void PropertyCoalesceKernel(RaceEntryBox[] b)
    {
        int i = ThreadIndex.X;
        b[i].Tag ??= 7;
    }

    // The getter changes the element it runs on: it is read and written
    [GpuKernel]
    public static void MutatingGetterKernel(RaceEntryBox[] b, int[] o)
    {
        int i = ThreadIndex.X;
        o[i] = b[i].NextHit;
    }

    // Named arguments in another order than the parameters: the location is told by its parameter, and each report
    // names the value stored and the value compared with
    [GpuKernel]
    public static void ReorderedAtomicsKernel(int[] c)
    {
        Interlocked.Add(value: 5, location1: ref c[0]);
        Interlocked.CompareExchange(comparand: 1, location1: ref c[1], value: 9);
        Interlocked.CompareExchange(comparand: 2, value: 8, location1: ref c[2]);
        Interlocked.CompareExchange(ref c[3], comparand: 3, value: 7);
    }

    // The callee reports the read and the write of its ref parameter; the call reports nothing
    [GpuKernel]
    public static void RefParameterKernel(int[] a) => AddOne(ref a[ThreadIndex.X]);

    // o[i] = Get(a, i): the read is in a device function that does not suspend, which the managed path runs as a
    // managed version
    [GpuKernel]
    public static void DeviceFunctionReadKernel(int[] a, int[] o)
    {
        int i = ThreadIndex.X;
        o[i] = Get(a, i);
    }

    // o[i] = a[b[i]]: two reads and a write
    [GpuKernel]
    public static void NestedIndexKernel(int[] a, int[] b, int[] o)
    {
        int i = ThreadIndex.X;
        o[i] = a[b[i]];
    }

    // An atomic add, a compare-and-swap whose result is used and an Interlocked.Add of that result: no plain access
    [GpuKernel]
    public static void AtomicsKernel(int[] c)
    {
        Gpu.AtomicAdd(ref c[0], 1);
        int old = Interlocked.CompareExchange(ref c[1], 1, 0);
        Interlocked.Add(ref c[2], old);
    }

    // A subtraction reports the value it adds (the negation), an addition of -1 the value it was given, a 64-bit
    // compare-and-swap both its values
    [GpuKernel]
    public static void NegatedAndWideAtomicsKernel(int[] c, long[] w)
    {
        Gpu.AtomicSub(ref c[0], 5);
        Interlocked.Add(ref c[1], -1);
        Interlocked.CompareExchange(ref w[0], 0x1122334455667788L, long.MinValue + 3);
    }

    [GpuDeviceFunction]
    private static void AddOne(ref int x) => x += 1;

    [GpuDeviceFunction]
    private static int Get(int[] a, int i) => a[i];
}
