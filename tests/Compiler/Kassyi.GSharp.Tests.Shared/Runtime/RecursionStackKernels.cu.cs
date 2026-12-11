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

/// <summary>A struct whose primary constructor calls itself in a field initializer.</summary>
public partial struct RecursionPrimaryConstructor(int n)
{
    public int Value = n == 0 ? 0 : 1 + new RecursionPrimaryConstructor(n - 1).Value;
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

    [GpuKernel]
    public static void PrimaryConstructorKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = new RecursionPrimaryConstructor(depths[tid]).Value;
    }

    // A recursive local function with a using, in a kernel that is not recursive itself and has no barrier
    [GpuKernel]
    public static void LocalFunctionUsingKernel(int[] depths, int[] counts, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;

        int Down(int n)
        {
            using (var guard = new RecursionDisposeCounter { Counts = counts, Slot = tid })
            {
                return n == 0 ? 0 : 1 + Down(n - 1);
            }
        }

        result[tid] = Down(depths[tid]);
    }

    // The same after a block barrier: the stack build runs a copy of the local function
    [GpuKernel]
    public static void LocalFunctionUsingAfterBarrierKernel(int[] depths, int[] counts, int[] result)
    {
        int tid = ThreadIndex.X;
        var shared = new SharedMemory<int>(1);
        if (tid == 0)
        {
            shared[0] = 1;
        }

        Gpu.SyncThreads();

        int Down(int n)
        {
            using (var guard = new RecursionDisposeCounter { Counts = counts, Slot = tid })
            {
                return n == 0 ? 0 : 1 + Down(n - 1);
            }
        }

        result[tid] = Down(depths[tid]) + shared[0];
    }

    // About 32 KiB of locals: half the 64 KiB margin that the stack check keeps above the low end of the stack
    private const int WideLength = 8_000;

    // Each level fills a stack array, recurses, then reads it, so the array stays in the frame across the call.
    // Wide(n, seed) is n + 1
    [GpuDeviceFunction]
    public static int Wide(int n, int seed)
    {
        int[] scratch = new int[WideLength];
        for (int k = 0; k < WideLength; k++)
        {
            scratch[k] = seed + k;
        }

        int below = n == 0 ? 0 : Wide(n - 1, seed);
        int slot = n % WideLength;
        return below + scratch[slot] - seed - slot + 1;
    }

    // About 1 KiB per level: moves the start of Wide down the stack by `pad` KiB
    [GpuDeviceFunction]
    public static int Padded(int pad, int n, int seed)
    {
        int[] filler = new int[256];
        filler[pad % 256] = pad;
        int value = pad == 0 ? Wide(n, seed) : Padded(pad - 1, n, seed);
        return value + filler[pad % 256] - pad;
    }

    [GpuKernel]
    public static void WideKernel(int[] pads, int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = Padded(pads[tid], depths[tid], tid);
    }
}
