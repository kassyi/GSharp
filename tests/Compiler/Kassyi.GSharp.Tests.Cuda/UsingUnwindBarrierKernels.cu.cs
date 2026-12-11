using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cuda;

/// <summary>A resource whose <c>Dispose</c> waits at a block barrier that counts a fixed number of arrivals.</summary>
public unsafe struct BarrierWaitingResource : IDisposable
{
    public ulong* Barrier;
    public int[] Log;

    public void Dispose()
    {
        Log[0] = 1;
        Gpu.MBarrierArrive(ref *Barrier);
        Gpu.MBarrierWait(ref *Barrier, 0);
        Log[1] = 1;
    }
}

/// <summary>
/// Kernels for <see cref="UsingUnwindBarrierTests"/>: a thread that fails inside a <c>using</c> whose <c>Dispose</c>
/// waits at an mbarrier until a slow thread arrives.
/// </summary>
[SkipSnapshotConsistency]
public static partial class UsingUnwindBarrierKernels
{
#pragma warning disable CS8509 // The switch expression below has no arm for the failing key on purpose
    // Thread 0 fails in the body of its using (keys[0] is 2) and its Dispose waits at the mbarrier of the block; thread
    // 32 arrives only after spin reads, so the wait polls many times, and its abort check runs, before it completes
    [GpuKernel]
    public static unsafe void DisposeWaitsAtMBarrierKernel(int[] keys, int[] log, int[] result, int spin)
    {
        int tid = ThreadIndex.X;
        var barrier = new SharedMemory<ulong>(1);
        if (tid == 0)
        {
            Gpu.MBarrierInit(ref barrier[0], (uint)BlockDimension.X);
        }

        Gpu.SyncThreads();
        fixed (ulong* p = &barrier[0])
        {
            if (tid == 0)
            {
                using (var r = new BarrierWaitingResource { Barrier = p, Log = log })
                {
                    result[0] = keys[0] switch { 0 => 1, 1 => 2 };
                }
            }
            else
            {
                int acc = 0;
                if (tid == 32)
                {
                    for (int i = 0; i < spin; i++)
                    {
                        acc += keys[i & 3];
                    }
                }

                result[tid] = acc + 1;
                Gpu.MBarrierArrive(ref *p);
                Gpu.MBarrierWait(ref *p, 0);
            }
        }
    }
#pragma warning restore CS8509
}
