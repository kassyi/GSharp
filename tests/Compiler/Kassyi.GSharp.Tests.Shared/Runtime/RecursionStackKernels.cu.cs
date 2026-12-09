using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>A disposable that counts its disposals per GPU thread, for the recursive function with a <c>using</c>.</summary>
public struct RecursionDisposeCounter : IDisposable
{
    public int[] Counts;
    public int Slot;

    public void Dispose() => Counts[Slot] = Counts[Slot] + 1;
}

/// <summary>A struct whose member calls itself.</summary>
public partial struct RecursionDepthWalker
{
    public int Step;

    [GpuDeviceFunction]
    public int Walk(int n) => n == 0 ? 0 : Step + Walk(n - 1);
}

/// <summary>
/// Recursive device functions for <see cref="RecursionStackTests"/>. Thread <c>tid</c> recurses <c>depths[tid]</c>
/// times, so one thread can run out of stack while the others of the launch finish.
/// </summary>
[SkipSnapshotConsistency]
public static partial class RecursionStackKernels
{
    [GpuDeviceFunction]
    public static int Deep(int n) => n == 0 ? 0 : 1 + Deep(n - 1);

    [GpuDeviceFunction]
    public static int Even(int n) => n == 0 ? 1 : Odd(n - 1);

    [GpuDeviceFunction]
    public static int Odd(int n) => n == 0 ? 0 : Even(n - 1);

    [GpuDeviceFunction]
    public static int Guarded(int n, int[] counts, int slot)
    {
        using (var guard = new RecursionDisposeCounter { Counts = counts, Slot = slot })
        {
            return n == 0 ? 0 : 1 + Guarded(n - 1, counts, slot);
        }
    }

    [GpuKernel]
    public static void DeepKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = Deep(depths[tid]);
    }

    [GpuKernel]
    public static void MutualKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = Even(depths[tid]);
    }

    [GpuKernel]
    public static void LocalFunctionKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int Down(int n) => n == 0 ? 0 : 2 + Down(n - 1);
        result[tid] = Down(depths[tid]);
    }

    [GpuKernel]
    public static void StructMemberKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        var walker = new RecursionDepthWalker { Step = 3 };
        result[tid] = walker.Walk(depths[tid]);
    }

    [GpuKernel]
    public static void GuardedKernel(int[] depths, int[] counts, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = Guarded(depths[tid], counts, tid);
    }

    // The recursion starts after a block barrier: the stack build (which runs one stack per thread) checks there too
    [GpuKernel]
    public static void AfterBarrierKernel(int[] depths, int[] result)
    {
        int tid = ThreadIndex.X;
        var shared = new SharedMemory<int>(1);
        if (tid == 0)
        {
            shared[0] = 1;
        }

        Gpu.SyncThreads();
        result[tid] = Deep(depths[tid]) + shared[0];
    }
}
