using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Generator;

// Kernels that use a string value without calling a device function that takes a string: the module still needs the
// string view header, because the kernel text names it
[SkipSnapshotConsistency("Generator case")]
public static partial class KernelOnlyStringKernels
{
    [GpuKernel]
    public static void ConditionalLengthKernel(int[] x, int[] o)
    {
        o[0] = (x[0] > 0 ? "a" : "bc").Length;
    }

    [GpuKernel]
    public static void ConditionalForEachKernel(int[] x, int[] o)
    {
        var sum = 0;
        foreach (var c in x[0] > 0 ? "a" : "b")
        {
            sum += c;
        }

        o[0] = sum;
    }

    [GpuKernel]
    public static void IsNullOrEmptyKernel(int[] x, int[] o)
    {
        o[0] = string.IsNullOrEmpty("abc") ? x[0] : 0;
    }
}
