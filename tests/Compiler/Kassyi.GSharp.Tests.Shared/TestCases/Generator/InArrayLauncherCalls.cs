#nullable enable
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Runtime.Interop;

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

    [GpuKernel]
    public static void ReadOnlyRefKernel(ref int[] a, int[] o)
    {
        o[0] = a[0];
    }
}

public static class Callers
{
    // Each call below is one error: the line numbers are those InArrayLauncherTests expects
    public static void Call(int[] x, int[] source, int[] o, GSharpArrayProxy p, GSharpArrayProxy q)
    {
        // CS1615: the launchers take an in / ref readonly array by value
        Kernels.LaunchInKernel(ref x, in x, source, o);
        Kernels.LaunchRefReadOnlyKernel(ref x, in x, source, o);
        Kernels.LaunchInKernelPtr(ref p, in p, q, q);
        Kernels.LaunchRefReadOnlyKernelPtr(ref p, in p, q, q);
        // CS1615: the pointer launcher takes a ref array that the kernel never assigns by value
        Kernels.LaunchReadOnlyRefKernelPtr(ref p, q);
        // CS1620: the pointer launcher takes a ref array that the kernel assigns by reference
        Kernels.LaunchInKernelPtr(p, q, q, q);
    }
}
