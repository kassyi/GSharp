using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// A ref struct that holds a SharedMemory<T> and lives across a barrier cannot be kept by the CPU state machine, which
// declares it again on every resume: GSH0039 at its declaration
public ref struct HolderOfSharedMemory
{
    public SharedMemory<int> Tile;
}

[SkipSnapshotConsistency("Diagnostics case")]
public static partial class SharedHolderAcrossBarrierKernels
{
    [GpuKernel]
    public static void HolderLiveAcrossBarrier(int[] data)
    {
        int t = ThreadIndex.X;
        HolderOfSharedMemory h = default;
        h.Tile = new SharedMemory<int>(64);
        h.Tile[t] = t + 1;
        Gpu.SyncThreads();
        data[t] = h.Tile[t];
    }

    // Written and read between two barriers only: not live across one
    [GpuKernel]
    public static void HolderBetweenBarriers(int[] data)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        HolderOfSharedMemory h = default;
        h.Tile = new SharedMemory<int>(64);
        h.Tile[t] = t + 1;
        data[t] = h.Tile[t];
        Gpu.SyncThreads();
    }
}
