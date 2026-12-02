using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Emission;

[SkipSnapshotConsistency("The hidden iteration mask of a call is checked by EmissionShapeTests")]
public static partial class IterationMaskCallKernels
{
    [GpuDeviceFunction]
    public static uint MaskOf() => Warp.ActiveMask();

    // A device function with a mask of its own and a loop of its own: the call in the loop passes the lanes of its
    // iteration of this loop, narrowed to the mask that this function was called with
    [GpuDeviceFunction]
    public static uint InLoop(int t)
    {
        uint mask = 0;
        for (int i = 0; i < 1 + (t & 1); i++)
        {
            mask = MaskOf();
        }

        return mask;
    }

    // Two local functions that call each other form a group; both read the mask and take the hidden parameter
    [GpuDeviceFunction]
    public static uint ThroughRecursiveLocalFunctions(int n)
    {
        uint Down() => ThreadIndex.X == 0 ? Warp.ActiveMask() : Up();
        uint Up() => Down();
        return Down() + (uint)n;
    }

    [GpuKernel]
    public static void Kernel(uint[] result)
    {
        int t = ThreadIndex.X;
        result[t] = InLoop(t) + ThroughRecursiveLocalFunctions(t & 3);
    }
}
