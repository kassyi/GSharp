using System;
using Kassyi.GSharp.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// A generic device function that does not use its type parameter, named without its class and without a call.
/// </summary>
[SkipSnapshotConsistency("Verified by GenericMethodGroupTests on the managed path, the native CPU build and CUDA")]
public static partial class GenericMethodGroupKernels
{
    [GpuDeviceFunction]
    public static int Descending<T>(int a, int b) => a > b ? -1 : (a < b ? 1 : 0);

    [GpuDeviceFunction]
    public static int Twice<T>(int x) => x * 2;

    [GpuKernel]
    public static void SortUnqualifiedGenericGroupKernel(Span<int> data)
    {
        if ((ThreadIndex.X | ThreadIndex.Y | ThreadIndex.Z | BlockIndex.X | BlockIndex.Y | BlockIndex.Z) == 0)
        {
            data.Sort(Descending<int>);
        }
    }

    // results[0] = the sum of the doubled elements
    [GpuKernel]
    public static void SelectUnqualifiedGenericGroupKernel(int[] data, int[] results)
    {
        if (ThreadIndex.X != 0)
        {
            return;
        }

        results[0] = data.AsStackEnumerable().Select(Twice<int>).Sum();
    }

    // results[0] = the doubled first element, through a local delegate that holds the group
    [GpuKernel]
    public static void LocalDelegateGenericGroupKernel(int[] data, int[] results)
    {
        if (ThreadIndex.X != 0)
        {
            return;
        }

        Func<int, int> twice = Twice<int>;
        results[0] = twice(data[0]);
    }
}
