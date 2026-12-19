#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A <c>goto</c> to a label inside nested <c>Gpu.ForUnroll</c> bodies (#641). Each copy of the inner body has a label
/// of its own in the C++, so the kernel builds on native and CUDA.
/// </summary>
[SkipSnapshotConsistency("Verified by NestedUnrollLabelDifferentialTests and EmissionShapeTests")]
public static partial class NestedUnrollLabelDifferentialKernels
{
    // The copy of i == 1, j == 0 jumps back to its label once (back guards the second jump)
    [GpuKernel]
    public static void NestedUnrollGotoOnce(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= xs.Length)
        {
            return;
        }

        int x = xs[tid] & 0x3FF;
        int acc = 0;
        int back = 0;
        Gpu.ForUnroll(0, 2, i =>
        {
            Gpu.ForUnroll(0, 2, j =>
            {
            Again:
                acc += (((i * 2) + j + 1) * 3) + (x & 7);
                if (i == 1 && j == 0 && back == 0 && (x & 1) != 0)
                {
                    back = 1;
                    goto Again;
                }
            });
        });

        r[tid] = acc;
    }
}
