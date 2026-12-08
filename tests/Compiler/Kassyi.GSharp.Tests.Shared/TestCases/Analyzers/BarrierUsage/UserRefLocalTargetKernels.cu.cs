using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class UserRefLocalTargetKernels
{
    [GpuDeviceFunction]
    public static ref bool GetSlot(bool[] values, int[] log, int i) => ref values[i];

    [GpuDeviceFunction]
    public static bool Right(int[] log, int i)
    {
        Gpu.SyncThreads();
        return true;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void UserRefLocalKernel(bool[] values, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0039 only: the ref local is the user's, and the target here is a variable
        ref bool slot = ref GetSlot(values, log, i);
        slot = Right(log, i);
    }
}
