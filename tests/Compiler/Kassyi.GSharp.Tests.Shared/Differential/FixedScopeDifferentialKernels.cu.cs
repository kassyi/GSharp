using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Kernels whose <c>fixed</c> statement ends before a barrier. The pinned local lives only to the end of its
/// statement, so a barrier after it must not move the local into the CPU state machine's frame.
/// </summary>
[SkipSnapshotConsistency("Verified by FixedScopeDifferentialTests on the managed, native and CUDA paths")]
public static unsafe partial class FixedScopeDifferentialKernels
{
    [GpuKernel]
    public static void FixedThenBarrierKernel(int[] data, int[] other, uint[] result)
    {
        int t = ThreadIndex.X;
        int g = BlockIndex.X * BlockDimension.X + t;
        fixed (int* p = data)
        {
            result[g] = (uint)p[g];
        }

        Gpu.SyncThreads();
        result[g] += 0x100u;
    }

    [GpuKernel]
    public static void FixedThenBarrierInLoopKernel(int[] data, int[] other, uint[] result)
    {
        int t = ThreadIndex.X;
        int g = BlockIndex.X * BlockDimension.X + t;
        for (int i = 0; i < 3; i++)
        {
            fixed (int* p = data)
            {
                result[g] = result[g] * 3u + (uint)p[g];
            }

            Gpu.SyncThreads();
        }
    }

    [GpuKernel]
    public static void FixedTwoDeclaratorsThenBarrierKernel(int[] data, int[] other, uint[] result)
    {
        int t = ThreadIndex.X;
        int g = BlockIndex.X * BlockDimension.X + t;
        fixed (int* p = data, q = other)
        {
            result[g] = (uint)(p[g] * 16 + q[g]);
        }

        Gpu.SyncThreads();
        result[g] += 0x1000u;
    }

    [GpuKernel]
    public static void FixedInNestedBlockThenBarrierKernel(int[] data, int[] other, uint[] result)
    {
        int t = ThreadIndex.X;
        int g = BlockIndex.X * BlockDimension.X + t;
        {
            fixed (int* p = data)
            {
                result[g] = (uint)p[g];
            }

            Gpu.SyncThreads();
            result[g] += 0x100u;
        }

        Gpu.SyncThreads();
        result[g] += 0x10000u;
    }

    [GpuKernel]
    public static void FixedSameNameAfterBarrierKernel(int[] data, int[] other, uint[] result)
    {
        int t = ThreadIndex.X;
        int g = BlockIndex.X * BlockDimension.X + t;
        fixed (int* p = data)
        {
            result[g] = (uint)p[g];
        }

        Gpu.SyncThreads();
        fixed (int* p = other)
        {
            result[g] = result[g] * 16u + (uint)p[g];
        }
    }

    [GpuKernel]
    public static void BarrierThenFixedKernel(int[] data, int[] other, uint[] result)
    {
        int t = ThreadIndex.X;
        int g = BlockIndex.X * BlockDimension.X + t;
        result[g] = 3u;
        Gpu.SyncThreads();
        fixed (int* p = data)
        {
            result[g] += (uint)p[g];
        }
    }
}
