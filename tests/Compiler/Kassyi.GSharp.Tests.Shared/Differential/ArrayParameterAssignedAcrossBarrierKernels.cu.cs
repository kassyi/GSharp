#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Kernels that assign a by-value array parameter: C# gives the callee its own variable, so the assignment is not seen by
/// the caller, and a barrier between the assignment and the read must not bring back the argument.
/// </summary>
public static partial class ArrayParameterAssignedAcrossBarrierKernels
{
    /// <summary>Assigns <paramref name="data"/> before a barrier and reads it after it.</summary>
    [GpuKernel]
    public static void AssignBeforeBarrierKernel(int[] data, int[] other, int[] o)
    {
        int i = ThreadIndex.X;
        data = other;
        Gpu.SyncThreads();
        o[i] = data[i];
    }

    /// <summary>Assigns <paramref name="data"/> after each of two barriers, so every resume keeps the latest value.</summary>
    [GpuKernel]
    public static void AssignBetweenBarriersKernel(int[] data, int[] other, int[] third, int[] o)
    {
        int i = ThreadIndex.X;
        Gpu.SyncThreads();
        data = other;
        Gpu.SyncThreads();
        o[i] = data[i];
        data = third;
        Gpu.SyncThreads();
        o[i] += 100 * data[i];
    }

    /// <summary>Assigns <paramref name="data"/> in a kernel without a barrier: the body writes the parameter itself.</summary>
    [GpuKernel]
    public static void AssignWithoutBarrierKernel(int[] data, int[] other, int[] o)
    {
        int i = ThreadIndex.X;
        data = other;
        o[i] = data[i];
    }

    /// <summary>Reads <paramref name="data"/> after a barrier without assigning it.</summary>
    [GpuKernel]
    public static void ReadAfterBarrierKernel(int[] data, int[] o)
    {
        int i = ThreadIndex.X;
        Gpu.SyncThreads();
        o[i] = data[i];
    }
}
