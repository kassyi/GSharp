#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// The kernel that the static initializers of the same class launch (StaticInitializerLaunchState.cs); the launch
/// writes <c>ThreadIndex.X + 1</c> to each element, so a launcher that ran gives a known array.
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
}
