#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Differential;

[SkipSnapshotConsistency("Verified by WarpActiveMaskAnyIterationTests on every CPU path and every barrier model")]
public static partial class WarpActiveMaskAnyIterationKernels
{
    // Slot s of a lane holds the unscoped read of iteration s (the lanes with (t & 3) >= s), slot 4 + s the default
    // overload at the same place, and slot 8 the read of a device function that the even lanes call
    [GpuKernel]
    public static void AnyIterationInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i <= (t & 3); i++)
        {
            result[t + 32 * i] = Warp.ActiveMask(ActiveMaskScope.AnyIteration);
            result[t + 128 + 32 * i] = Warp.ActiveMask();
        }

        if ((t & 1) == 0)
        {
            result[t + 256] = ReadAnyIteration();
        }
    }

    [GpuDeviceFunction]
    public static uint ReadAnyIteration() => Warp.ActiveMask(ActiveMaskScope.AnyIteration);
}
