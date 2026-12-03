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
    // Assigns src to dst, then a thread whose key is FailKey fails; every other thread spends <cycles> clock cycles of
    // the multiprocessor before it writes its value, so that the launch ends long after the failure was recorded
    [GpuKernel]
    public static void AssignThenFailKernel(int[] keys, long cycles, int[] src, ref int[] dst, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        dst = src;
        int value = keys[tid] switch { 0 => tid, 1 => -tid };
        ulong start = Gpu.Clock64();
        while ((long)(Gpu.Clock64() - start) < cycles)
        {
        }

        result[tid] = value;
    }
#pragma warning restore CS8509
}
