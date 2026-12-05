#nullable enable
using Kassyi.GSharp.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// The kernel that the static initializers of the same class launch (StaticInitializerLaunchState.cs); the launch
/// writes <c>ThreadIndex.X + 1</c> to each element, so a launcher that ran gives a known array. The failing kernel has
/// an error site, so its error carries a source location only when the launch registered the error site table.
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

    [GpuKernel]
    public static void OutOfRangeKernel(int[] data, int index, int[] result)
    {
        if (ThreadIndex.X == 0)
        {
            result[0] = data.AsStackEnumerable().ElementAt(index);
        }
    }
}
