#nullable enable
using Kassyi.GSharp.Core;

namespace InArrayLaunchers;

public static partial class Kernels
{
    [GpuKernel]
    public static void InKernel(ref int[] a, in int[] k, int[] source, int[] o)
    {
        a = source;
        o[0] = k[0];
    }

    [GpuKernel]
    public static void RefReadOnlyKernel(ref int[] a, ref readonly int[] k, int[] source, int[] o)
    {
        a = source;
        o[0] = k[0];
    }
}

public static class Callers
{
    // The launchers take k by value: passing the variable of a by reference is CS1615 on lines 28 and 29
    public static void Call(int[] x, int[] source, int[] o)
    {
        Kernels.LaunchInKernel(ref x, in x, source, o);
        Kernels.LaunchRefReadOnlyKernel(ref x, in x, source, o);
    }
}
