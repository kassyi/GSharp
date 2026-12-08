// ReSharper disable All
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// Kernels whose threads of one block wait at <c>Gpu.SyncThreads</c> and at <c>Gpu.SyncGrid</c> (#2421). On the GPU the
/// grid barrier waits at <c>__syncthreads</c> inside, so a block whose threads are split between the two never completes
/// the launch; the CPU paths report it with the place of both waits. The kernels that are valid (each block is uniform, or
/// the thread that does not wait has finished) are here for the values they must still write.
/// </summary>
public static partial class BarrierSplitKernels
{
    // Thread 0 waits at a block barrier, the others at a grid sync
    [GpuKernel(Cooperative = true)]
    public static void MixedBarrierKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (ThreadIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    // The split is in the second phase
    [GpuKernel(Cooperative = true)]
    public static void MixedBarrierAfterGridSyncKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        a[gid] = 10;
        Gpu.SyncGrid();
        if (ThreadIndex.X != 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 20;
    }

    // Lane 3 finishes first: it is not counted at the block barrier, so nothing is split
    [GpuKernel(Cooperative = true)]
    public static void ExitedLaneThenBarrierKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (ThreadIndex.X == 3) return;
        Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    // The block barrier is in a device function
    [GpuKernel(Cooperative = true)]
    public static void MixedBarrierInDeviceFunctionKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (ThreadIndex.X == 0) WaitForBlock();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    [GpuDeviceFunction]
    public static void WaitForBlock()
    {
        Gpu.SyncThreads();
    }

    // The grid sync is the body form, which the stack model expands into grid syncs between the statements
    [GpuKernel(Cooperative = true)]
    public static void MixedBarrierBeforeGridSyncBodyKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (ThreadIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid(() =>
        {
            a[gid] = 1;
            a[gid] += 1;
        });
    }

    // The block barrier is inside the body of Gpu.SyncGrid
    [GpuKernel(Cooperative = true)]
    public static void MixedBarrierInGridSyncBodyKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        Gpu.SyncGrid(() =>
        {
            a[gid] = 1;
            if (ThreadIndex.X == 0) Gpu.SyncThreads();
            a[gid] += 1;
        });
    }

    // Thread 0 has finished, thread 1 waits at a block barrier and the others at a grid sync
    [GpuKernel(Cooperative = true)]
    public static void FinishedThenMixedBarrierKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (ThreadIndex.X == 0) return;
        if (ThreadIndex.X == 1) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    // Each block is uniform: block 0 waits at the block barrier before the grid sync, the other blocks do not
    [GpuKernel(Cooperative = true)]
    public static void BarrierInOneBlockKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (BlockIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    // Lane 3 finishes after the first grid sync; the other lanes wait at a block barrier in the second phase
    [GpuKernel(Cooperative = true)]
    public static void BarrierAfterGridSyncWithFinishedLaneKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        a[gid] = 10;
        Gpu.SyncGrid();
        if (ThreadIndex.X == 3) return;
        Gpu.SyncThreads();
        a[gid] = 20;
    }

    // Every block is split, so each of them could be reported: the report names the lowest block
    [GpuKernel(Cooperative = true)]
    public static void BothBlocksSplitKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (ThreadIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    // Two-dimensional grid and blocks: only the thread (2,1,0) of the blocks of the row 1 waits at the block barrier. The
    // report must name the coordinates of the lowest such block and of that thread, not the transposed ones
    [GpuKernel(Cooperative = true)]
    public static void SplitInOneTwoDimensionalBlockKernel(int[] a)
    {
        int block = BlockIndex.Y * GridDimension.X + BlockIndex.X;
        int gid = block * (BlockDimension.X * BlockDimension.Y) + ThreadIndex.Y * BlockDimension.X + ThreadIndex.X;
        if (BlockIndex.Y == 1 && ThreadIndex.X == 2 && ThreadIndex.Y == 1) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    // Block 2 is split while thread 0 of each of the blocks from 4 on finishes and the others wait at the grid sync: with
    // the blocks running in parallel, the report of any of them could come first, and the lowest block is the one named
    [GpuKernel(Cooperative = true)]
    public static void SplitBelowFinishedRepresentativeKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (BlockIndex.X >= 4 && ThreadIndex.X == 0) return;
        if (BlockIndex.X == 2 && ThreadIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    // The reverse: thread 0 of block 2 finishes while the others wait, and the blocks from 4 on are split
    [GpuKernel(Cooperative = true)]
    public static void FinishedRepresentativeBelowSplitKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (BlockIndex.X == 2 && ThreadIndex.X == 0) return;
        if (BlockIndex.X >= 4 && ThreadIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    // Two block barriers and two grid syncs, and a long name: the report names several candidates of each kind, and with
    // them it does not fit the error slot of a native launch together with its advice
    [GpuKernel(Cooperative = true)]
    public static void SplitWithSeveralBarriersAndGridSyncsInAKernelWithAnUnusuallyLongNameKernel(int[] a)
    {
        int gid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (ThreadIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }

    // Two-dimensional grid and blocks: the threads of the row 0 of block (2,1,0) wait at the block barrier and the others
    // of that block at the grid sync. The lowest thread of each kind, (0,0,0) and (0,1,0), has x and y that differ in the
    // second, and the block (2,1,0) in the first, so that a swapped x and y of the grid sync thread or of the block shows
    [GpuKernel(Cooperative = true)]
    public static void SplitRowOfOneTwoDimensionalBlockKernel(int[] a)
    {
        int block = BlockIndex.Y * GridDimension.X + BlockIndex.X;
        int gid = block * (BlockDimension.X * BlockDimension.Y) + ThreadIndex.Y * BlockDimension.X + ThreadIndex.X;
        if (BlockIndex.X == 2 && BlockIndex.Y == 1 && ThreadIndex.Y == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }
}
