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

    // Two-dimensional grid and blocks: only the thread (1,0,0) of the block (0,1,0) waits at the block barrier. The
    // report must name the coordinates of that block and thread, not the transposed ones
    [GpuKernel(Cooperative = true)]
    public static void SplitInOneTwoDimensionalBlockKernel(int[] a)
    {
        int block = BlockIndex.Y * GridDimension.X + BlockIndex.X;
        int gid = block * (BlockDimension.X * BlockDimension.Y) + ThreadIndex.Y * BlockDimension.X + ThreadIndex.X;
        if (BlockIndex.Y == 1 && ThreadIndex.X == 1 && ThreadIndex.Y == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[gid] = 1;
    }
}
