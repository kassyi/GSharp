using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cuda;

/// <summary>
/// Kernels for <see cref="ArrayReferenceLaunchTests"/>: kernels that assign a <c>ref</c> or <c>out</c> array parameter,
/// which the CUDA launcher passes through a slot that it reads back after the launch.
/// </summary>
public static partial class ArrayReferenceLaunchKernels
{
    /// <summary>The key that makes a thread fail.</summary>
    public const int FailKey = 2;

    // Waits at the grid barrier, which counts a fixed number of arrivals, then assigns src to dst
    [GpuKernel(Cooperative = true)]
    public static void PickAfterGridSyncKernel(int[] src, out int[] dst)
    {
        Gpu.SyncGrid();
        dst = src;
    }

#pragma warning disable CS8509 // The switch expression below leaves FailKey unmatched on purpose
    // Thread 0 assigns src to dst; then a thread whose key is FailKey fails, and every other thread writes its value
    [GpuKernel]
    public static void AssignThenFailKernel(int[] keys, int[] src, ref int[] dst, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid == 0)
        {
            dst = src;
        }

        int value = keys[tid] switch { 0 => tid, 1 => -tid };
        result[tid] = value;
    }
#pragma warning restore CS8509

    // Assigns src to dst and returns one value per thread, which the launcher collects into an array of its own
    [GpuKernel]
    public static int PickAndCountKernel(int[] src, out int[] dst)
    {
        dst = src;
        return 1;
    }

#pragma warning disable CS8509 // The switch expression below leaves FailKey unmatched on purpose
    // Every thread assigns src to the out parameter dst; then a thread whose key is FailKey fails, and every other thread
    // writes its value
    [GpuKernel]
    public static void AssignOutThenFailKernel(int[] keys, int[] src, out int[] dst, int[] result)
    {
        dst = src;
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int value = keys[tid] switch { 0 => tid, 1 => -tid };
        result[tid] = value;
    }
#pragma warning restore CS8509
}
