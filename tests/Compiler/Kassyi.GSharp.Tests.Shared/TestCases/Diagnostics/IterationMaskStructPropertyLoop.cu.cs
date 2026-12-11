using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

[SkipSnapshotConsistency("A rejected form: IterationMaskUnsupportedFormsTests checks the diagnostic")]
public static partial class IterationMaskStructPropertyLoopKernels
{
    [GpuKernel]
    public static void PropertyKernel(uint[] result, MaskLoopProperty value)
    {
        result[ThreadIndex.X] = value.Bits;
    }
}

public struct MaskLoopProperty
{
    public uint Bits
    {
        get
        {
            uint mask = 0;
            for (int i = 0; i < 1 + (ThreadIndex.X & 1); i++)
            {
                mask = Warp.ActiveMask();
            }

            return mask;
        }
    }
}
