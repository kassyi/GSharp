using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.StateMachines;

// The pointer of a fixed statement lives to the end of that statement. FixedThenBarrier ends the statement before the
// barrier, so 'p' stays a local; FixedWithBarrierInside holds the barrier in the statement, so 'p' lives across it.
public static unsafe class FixedScopeDemo
{
    [GpuDeviceFunction]
    public static void FixedThenBarrier(int[] a, int[] b)
    {
        int t = ThreadIndex.X;
        fixed (int* p = a)
        {
            b[t] = p[t];
        }

        Gpu.SyncThreads();
        b[t] += 1;
    }

    [GpuDeviceFunction]
    public static void FixedWithBarrierInside(int[] a, int[] b)
    {
        int t = ThreadIndex.X;
        fixed (int* p = a)
        {
            Gpu.SyncThreads();
            b[t] = p[t];
        }
    }
}
