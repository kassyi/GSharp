#nullable enable
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cuda;

/// <summary>
/// The kernels that the static initializers of the same class launch (StaticInitializerLaunchState.cs). <c>CountKernel</c>
/// writes <c>ThreadIndex.X + 1</c> to each element, so a launcher that ran gives a known array. <c>ByAddressKernel</c> has
/// an <c>in</c> parameter next to a <c>ref</c> one, so its launcher has a second CUDA function that it resolves when the
/// two arguments are the same variable.
/// </summary>
[SkipSnapshotConsistency("Verified by StaticInitializerLaunchTests")]
public static partial class StaticInitializerLaunchKernels
{
    [GpuKernel]
    public static void CountKernel(int[] values)
    {
        int tid = ThreadIndex.X;
        values[tid] = tid + 1;
    }

    // C# gives the value of 'first' after the write when both parameters are the same variable: an in parameter is a
    // reference
    [GpuKernel]
    public static void ByAddressKernel(in int first, ref int second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            second += 10;
            observed[0] = first;
        }
    }
}
