using Kassyi.GSharp.Core;
using StackTraitsCase;

namespace BarrierSitePlacesImportedCase;

// The inputs of BarrierSitePlacesTests for a device function of another assembly (StackTraitsLib): its record says
// whether it reaches a block barrier and whether it reaches a grid sync, not where
[SkipSnapshotConsistency("Input for BarrierSitePlaces cross-assembly tests")]
public static partial class ImportedKernels
{
    [GpuKernel(Cooperative = true)]
    public static void ImportedBlockBarrierKernel(int[] data)
    {
        if (ThreadIndex.X == 0) StackTraitsLib.WaitBlock(data, ThreadIndex.X);
        Gpu.SyncGrid();
    }

    // The call that reaches a grid sync may reach a Gpu.SyncThreads too, so it is a candidate of the block barriers; it
    // follows the Gpu.SyncThreads that is known to be one
    [GpuKernel(Cooperative = true)]
    public static void ImportedGridSyncFirstKernel(int[] data)
    {
        StackTraitsLib.WaitGrid();
        if (ThreadIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
    }

    // The call that reaches a grid sync is in a device function that the kernel calls before the one with the
    // Gpu.SyncThreads, so that only the order of the places, not the order of the calls, puts the known barrier first
    [GpuKernel(Cooperative = true)]
    public static void ImportedGridSyncInEarlierFunctionKernel(int[] data)
    {
        GridWaiter();
        BlockWaiter();
        Gpu.SyncGrid();
    }

    [GpuDeviceFunction]
    private static void GridWaiter()
    {
        StackTraitsLib.WaitGrid();
    }

    [GpuDeviceFunction]
    private static void BlockWaiter()
    {
        Gpu.SyncThreads();
    }
}
