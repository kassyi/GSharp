using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Analyzers.StackArrays;

// GSH0091: a stack array assigned to a ref or out array parameter of a kernel, which the launcher would give the caller
// after the kernel's C++ scope has ended
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static partial class RefArrayParameterStackArrayKernels
{
    [GpuKernel]
    public static void RefKernel(ref int[] a)
    {
        int[] local = new int[4];
        a = local;
    }

    [GpuKernel]
    public static void OutKernel(out int[] a)
    {
        int[] local = { 1, 2 };
        a = local;
    }
}
