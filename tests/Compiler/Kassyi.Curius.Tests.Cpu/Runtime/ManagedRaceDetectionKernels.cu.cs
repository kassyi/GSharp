#nullable enable
using System;
using System.Threading;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>An element with one volatile field, which the detector does not check.</summary>
public struct RaceVolatileCell
{
    public volatile int Value;
}

/// <summary>An element of the struct arrays of <see cref="ManagedRaceDetectionKernels"/>: two properties and two fields.</summary>
public struct RaceDetectionPoint
{
    public int FieldX;
    public int FieldY;

    public int X { get; set; }

    public int Y { get; set; }
}

/// <summary>An element with a field and a readonly set accessor, which cannot change the field.</summary>
public struct RaceReadonlySetterPoint
{
    public int FieldX;
    public int[] Sink;

    public int Mirror
    {
        get => FieldX;
        readonly set => Sink[0] = value;
    }
}

/// <summary>
/// Kernels that the race detector of the managed path judges (<see cref="ManagedRaceDetectionTests"/>): each one is
/// either free of a data race or has exactly the race its comment names, so that the detector is right when a launch
/// throws <see cref="GpuDataRaceException"/> and when it does not.
/// </summary>
[SkipSnapshotConsistency("Run by ManagedRaceDetectionTests, which checks what the race detector of the managed path reports")]
public static partial class ManagedRaceDetectionKernels
{
    // Each thread writes its own element of a and reads its own element of b
    [GpuKernel]
    public static void OwnElementKernel(int[] a, int[] b)
    {
        int t = ThreadIndex.X;
        a[t] = b[t] + 1;
    }

    // Every thread reads what its neighbour wrote before the barrier
    [GpuKernel]
    public static void NeighbourAfterBarrierKernel(int[] a, int[] output, int n)
    {
        int t = ThreadIndex.X;
        a[t] = t;
        Gpu.SyncThreads();
        output[t] = a[(t + 1) % n];
    }

    // The same through shared memory, read in the opposite order
    [GpuKernel]
    public static void SharedReverseKernel(int[] output, int n)
    {
        var sh = new SharedMemory<int>(64);
        int t = ThreadIndex.X;
        sh[t] = t;
        Gpu.SyncThreads();
        output[t] = sh[n - 1 - t];
    }

    // One warp: the neighbour lane's write is ordered by the Gpu.SyncWarp of the whole warp
    [GpuKernel]
    public static void WarpNeighbourKernel(int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        a[t] = t;
        Gpu.SyncWarp();
        output[t] = a[t ^ 1];
    }

    // The updates of one family commute, and none of their results is used: no race, and the order does not matter
    [GpuKernel]
    public static void AtomicCountKernel(int[] a)
    {
        Interlocked.Add(ref a[0], 1);
    }

    // The result of the increment is the slot each thread writes to: no race, but the slots depend on the order
    [GpuKernel]
    public static void AtomicSlotKernel(int[] count, int[] output)
    {
        int t = ThreadIndex.X;
        int slot = Interlocked.Add(ref count[0], 1);
        output[slot - 1] = t;
    }

    // Each thread writes its own element of an array that a struct argument holds
    [GpuKernel]
    public static void StructArgumentKernel(RaceRangeHolder p)
    {
        int t = ThreadIndex.X;
        p.Data[t] = t;
    }

    // The same array, but every thread writes the first element
    [GpuKernel]
    public static void StructArgumentSameElementKernel(RaceRangeHolder p)
    {
        p.Data[0] = ThreadIndex.X;
    }

    // Two threads write different properties of one element: the property setters are not checked, and the fields they
    // stand for differ
    [GpuKernel]
    public static void PropertyWritesKernel(RaceDetectionPoint[] a)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            a[0].X = 1;
        }
        else if (t == 1)
        {
            a[0].Y = 2;
        }
    }

    // Two threads write the same field of one element: a race
    [GpuKernel]
    public static void FieldWritesKernel(RaceDetectionPoint[] a)
    {
        int t = ThreadIndex.X;
        if (t < 2)
        {
            a[0].FieldX = t;
        }
    }

    // Thread 0 sets a property of an element through its readonly set accessor and thread 1 does the same to another
    // element: no race
    [GpuKernel]
    public static void ReadonlySetterOfOwnElementKernel(RaceReadonlySetterPoint[] a)
    {
        int t = ThreadIndex.X;
        if (t < 2)
        {
            a[t].Mirror = t + 1;
        }
    }

    // Phase one: each thread writes its own element; the grid sync; phase two: each thread reads an element that a thread of
    // another block wrote
    [GpuKernel(Cooperative = true)]
    public static void CooperativePhasesKernel(int[] a, int[] output)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int total = GridDimension.X * BlockDimension.X;
        a[gid] = gid;
        Gpu.SyncGrid();
        output[gid] = a[(gid + BlockDimension.X) % total];
    }

    // Every thread writes the first element of static shared memory before the grid sync: a race of the first phase
    [GpuKernel(Cooperative = true)]
    public static void CooperativeSharedRaceBeforeSyncKernel(int[] output)
    {
        var sh = new SharedMemory<int>(8);
        int tid = ThreadIndex.X;
        sh[0] = tid;
        Gpu.SyncGrid();
        output[BlockIndex.X * BlockDimension.X + tid] = tid;
    }

    // Every thread writes the first element of static shared memory after the grid sync: the block resumed in the second
    // phase and the region it declared in the first one is still its shared memory
    [GpuKernel(Cooperative = true)]
    public static void CooperativeSharedRaceAfterSyncKernel(int[] output)
    {
        var sh = new SharedMemory<int>(64);
        int tid = ThreadIndex.X;
        sh[tid] = tid;
        Gpu.SyncGrid();
        sh[0] = tid;
        output[BlockIndex.X * BlockDimension.X + tid] = tid;
    }

    // The same with dynamic shared memory
    [GpuKernel(Cooperative = true)]
    public static void CooperativeDynamicSharedRaceAfterSyncKernel(int[] output, int count)
    {
        var sh = new SharedMemory<int>(count);
        int tid = ThreadIndex.X;
        sh[tid] = tid;
        Gpu.SyncGrid();
        sh[0] = tid;
        output[BlockIndex.X * BlockDimension.X + tid] = tid;
    }

    // After the grid sync each thread writes its own element and a barrier orders the read of a neighbour: no race
    [GpuKernel(Cooperative = true)]
    public static void CooperativeSharedOrderedAfterSyncKernel(int[] output)
    {
        var sh = new SharedMemory<int>(64);
        int tid = ThreadIndex.X;
        sh[tid] = tid;
        Gpu.SyncGrid();
        sh[tid] = tid + 1;
        Gpu.SyncThreads();
        output[BlockIndex.X * BlockDimension.X + tid] = sh[(tid + 1) % BlockDimension.X];
    }

    // Every thread writes a field of the struct that the reference holds, after a barrier
    [GpuKernel]
    public static void RefStructKernel(ref RaceDetectionPoint p)
    {
        Gpu.SyncThreads();
        p.FieldX = ThreadIndex.X;
    }

    // Thread 0 writes a field of the struct that the ref argument holds, the other threads read the field through a ref
    // readonly argument of the same variable, with no barrier between them
    [GpuKernel]
    public static void RefReadOnlyStructKernel(ref RaceDetectionPoint w, ref readonly RaceDetectionPoint r, int[] output)
    {
        var tid = ThreadIndex.X;
        if (tid == 0)
        {
            w.FieldX = 1;
        }
        else
        {
            output[tid] = r.FieldX;
        }
    }

    // Every thread of a block writes the element of the block: a race inside the first phase
    [GpuKernel(Cooperative = true)]
    public static void CooperativeRacingKernel(int[] a, int[] output)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        a[BlockIndex.X] = ThreadIndex.X;
        Gpu.SyncGrid();
        output[gid] = a[BlockIndex.X];
    }

    // Lane 0 writes, every lane takes part in a shuffle, lane 1 reads: a shuffle orders no memory
    [GpuKernel]
    public static void ShuffleThenReadKernel(int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            a[0] = 5;
        }

        int s = Warp.ShuffleSync(0xFFFFFFFFu, t, 0);
        if (t == 1)
        {
            output[1] = a[0] + s;
        }
    }

    // The same with Warp.ActiveMask(), which orders no memory either
    [GpuKernel]
    public static void ActiveMaskThenReadKernel(int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            a[0] = 5;
        }

        uint mask = Warp.ActiveMask();
        if (t == 1)
        {
            output[1] = a[0] + (int)(mask & 1u);
        }
    }

    // Lane 1 writes and finishes; lane 0 passes a Gpu.SyncWarp that names lane 1 and reads: lane 1 never arrived there
    [GpuKernel]
    public static void ExitedLaneWriteKernel(int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        if (t > 1)
        {
            return;
        }

        if (t == 1)
        {
            a[0] = 7;
            return;
        }

        Gpu.SyncWarp(0x3u);
        output[0] = a[0];
    }

    // Thread 0 writes through one argument, thread 1 reads through the other: a race when the launch passes the same array
    // twice, none when it passes two
    [GpuKernel]
    public static void AliasedArgumentsKernel(int[] a, int[] b, int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            a[0] = 1;
        }
        else if (t == 1)
        {
            output[1] = b[0];
        }
    }

    // Two threads of different warps write the first element
    [GpuKernel]
    public static void WriteFromTwoWarpsKernel(int[] a)
    {
        int t = ThreadIndex.X;
        if (t == 0 || t == 32)
        {
            a[0] = t;
        }
    }

    // Every thread writes the volatile field of the first element: the site is not checked
    [GpuKernel]
    public static void VolatileWriteKernel(RaceVolatileCell[] a)
    {
        a[0].Value = ThreadIndex.X;
    }

    // Every thread writes the same value to the same element: still a race
    [GpuKernel]
    public static void SameValueWriteKernel(int[] a)
    {
        a[0] = 1;
    }

    // Every thread writes the same element and then reaches a barrier, so that the stack model runs the kernel
    [GpuKernel]
    public static void WriteThenBarrierKernel(int[] a)
    {
        a[0] = ThreadIndex.X;
        Gpu.SyncThreads();
    }

    // Thread 0 writes if the block is 0, thread 1 if the block is 1: the blocks write one element, no block races inside
    [GpuKernel]
    public static void OtherBlockWriteKernel(int[] a)
    {
        if (ThreadIndex.X == BlockIndex.X)
        {
            a[0] = ThreadIndex.X + 1;
        }
    }

    // Every thread writes the first element of a span
    [GpuKernel]
    public static void SpanWriteKernel(Span<int> s)
    {
        s[0] = ThreadIndex.X;
    }

    // The same, with a barrier that puts the kernel on the stack model
    [GpuKernel]
    public static void SpanWriteBarrierKernel(Span<int> s)
    {
        s[0] = ThreadIndex.X;
        Gpu.SyncThreads();
    }

    // Each thread takes a block of the device heap, writes it, frees it, and the next thread takes the block again: the
    // earlier use of the address is not what the next thread's write is compared with
    [GpuKernel]
    public static unsafe void HeapReuseKernel(int[] output)
    {
        int t = ThreadIndex.X;
#pragma warning disable CURI0029 // The block is freed below
        int* block = (int*)Gpu.Unsafe.Malloc(16);
#pragma warning restore CURI0029
        block[0] = t;
        output[t] = block[0];
        Gpu.Unsafe.Free(block);
    }

    // Every thread writes the first element of an array
    [GpuKernel]
    public static void SameElementKernel(int[] a)
    {
        a[0] = ThreadIndex.X;
    }

    // Every thread passes <rounds> barriers, then writes the first element of an array: the race comes late, after any
    // other launch that started when this one began has ended
    [GpuKernel]
    public static void LateRaceAfterBarriersKernel(int[] a, int rounds)
    {
        for (int i = 0; i < rounds; i++)
        {
            Gpu.SyncThreads();
        }

        a[0] = ThreadIndex.X;
    }

    // Every thread adds to its own element between <rounds> barriers: no race at any point
    [GpuKernel]
    public static void OwnElementRoundsKernel(int[] a, int rounds)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < rounds; i++)
        {
            a[t] += 1;
            Gpu.SyncThreads();
        }
    }

    // Thread 0 updates atomically, thread 1 reads the element plainly
    [GpuKernel]
    public static void AtomicThenReadKernel(int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            Interlocked.Add(ref a[0], 1);
        }
        else if (t == 1)
        {
            output[1] = a[0];
        }
    }

    // Every thread writes the first element of shared memory
    [GpuKernel]
    public static void SharedSameElementKernel(int[] output)
    {
        var sh = new SharedMemory<int>(8);
        int t = ThreadIndex.X;
        sh[0] = t;
        Gpu.SyncThreads();
        output[t] = sh[0];
    }

    // The write is in a device function
    [GpuKernel]
    public static void DeviceFunctionWriteKernel(int[] a)
    {
        StoreFirst(a, ThreadIndex.X);
    }

    [GpuDeviceFunction]
    private static void StoreFirst(int[] a, int value)
    {
        a[0] = value;
    }

    // Thread 3 divides by zero; threads 5 and 6 race on the first element. The launch fails with the division, which
    // thread 3 reached first
    [GpuKernel]
    public static void DivideThenRaceKernel(int[] a, int[] zero)
    {
        int t = ThreadIndex.X;
        if (t == 3)
        {
            a[3] = 1 / zero[0];
        }

        if (t == 5 || t == 6)
        {
            a[0] = t;
        }
    }

    // Thread 0 writes the value of a call that waits at a barrier, the other threads read the element before the barrier:
    // the write happens after the barrier, so nothing races. The write goes through a field of an element, which the
    // stack form reports after the value
    [GpuKernel]
    public static void WaitingWriteKernel(Span<RaceCell> cells, int[] output)
    {
        int t = ThreadIndex.X;
        int before = cells[0].Value;
        if (t == 0)
        {
            cells[0].Value = WaitAndGet(1);
        }
        else
        {
            WaitAndGet(0);
        }

        output[t] = before;
    }

    // The same, but the other threads read after the barrier: the read and the write are in one epoch, a race
    [GpuKernel]
    public static void WaitingWriteRaceKernel(Span<RaceCell> cells, int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            cells[0].Value = WaitAndGet(1);
        }
        else
        {
            WaitAndGet(0);
            output[t] = cells[0].Value;
        }
    }

    // A compound assignment whose value waits: the write is not checked, and the read of the other threads before the
    // barrier does not make it a race
    [GpuKernel]
    public static void WaitingCompoundKernel(Span<RaceCell> cells, int[] output)
    {
        int t = ThreadIndex.X;
        int before = cells[0].Value;
        if (t == 0)
        {
            cells[0].Value += WaitAndGet(1);
        }
        else
        {
            WaitAndGet(0);
        }

        output[t] = before;
    }

    [GpuDeviceFunction]
    private static int WaitAndGet(int value)
    {
        Gpu.SyncThreads();
        return value + 1;
    }
}
