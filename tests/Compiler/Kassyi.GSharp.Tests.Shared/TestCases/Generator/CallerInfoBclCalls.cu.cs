using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Generator;

// Calls of the base class library and of G# types with an omitted caller-info string parameter: only a device function
// of the user takes the call site's string, so these calls and the module around them have no string view
[SkipSnapshotConsistency("Generator case")]
public static partial class CallerInfoBclCallKernels
{
    [GpuKernel]
    public static void SharedMemoryAndThrowIfNullKernel(int[] x, int[] o)
    {
        ArgumentNullException.ThrowIfNull(x);
        var shared = new SharedMemory<int>(4);
        shared[0] = x[0];
        o[0] = shared[0];
    }
}
