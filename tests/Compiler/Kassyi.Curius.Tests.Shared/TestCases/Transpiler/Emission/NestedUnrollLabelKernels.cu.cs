using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

[SkipSnapshotConsistency("Emission shapes checked line by line by EmissionShapeTests")]
public static partial class NestedUnrollLabelKernels
{
    // Each copy of the inner body gets its own label: C++ labels are scoped to the function, so a name shared by two
    // copies is a redefinition
    [GpuKernel]
    public static void LabelInNestedUnrollKernel(int[] a)
    {
        Gpu.ForUnroll(0, 2, i =>
        {
            Gpu.ForUnroll(0, 2, j =>
            {
            L:
                a[(i * 2) + j] += 1;
                if (a[0] < 0)
                {
                    goto L;
                }
            });
        });
    }

    // Three levels, the outer one starting below zero, with a label in the body of the outer level too
    [GpuKernel]
    public static void LabelInTripleUnrollKernel(int[] a)
    {
        Gpu.ForUnroll(-1, 2, i =>
        {
        M:
            a[0] += 1;
            if (a[1] < 0)
            {
                goto M;
            }

            Gpu.ForUnroll(0, 2, j =>
            {
                Gpu.ForUnroll(0, 2, k =>
                {
                L:
                    a[2] += i + j + k;
                    if (a[0] < 0)
                    {
                        goto L;
                    }
                });
            });
        });
    }
}
