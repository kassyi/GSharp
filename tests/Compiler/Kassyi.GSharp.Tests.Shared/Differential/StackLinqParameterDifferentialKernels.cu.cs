#nullable enable
using System;
using Kassyi.GSharp.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for a StackLinq query as the parameter of a device function. The C++ type of a query is a
/// template instance of the prelude that has no name to write, so the device function is a template over it; each case
/// passes a query of another type, and one device function also takes dynamic shared memory.
/// </summary>
public static partial class StackLinqParameterDifferentialKernels
{
    public const int Columns = 2;

    [GpuDeviceFunction]
    public static int SumPositive(StackEnumerable<ArrayEnumerator<int>, int> query, int offset) =>
        query.Where(static v => v > 0).Sum() + offset;

    [GpuDeviceFunction]
    public static int SumSelected(StackEnumerable<SelectEnumerator<ArrayEnumerator<int>, int, int>, int> query) =>
        query.Sum();

    [GpuDeviceFunction]
    public static int SumSpan(StackEnumerable<SpanEnumerator<int>, int> query) => query.Sum();

    [GpuDeviceFunction]
    public static int CountTwo(
        StackEnumerable<ArrayEnumerator<int>, int> first,
        StackEnumerable<SpanEnumerator<int>, int> second) =>
        first.Count() * 10 + second.Count();

    [GpuDeviceFunction]
    public static int SumInSharedMemory(StackEnumerable<ArrayEnumerator<int>, int> query, int count)
    {
        var shared = new SharedMemory<int>(count);
        shared[0] = query.Sum();
        return shared[0];
    }

    [GpuKernel]
    public static void PositiveKernel(int[] data, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = SumPositive(data.AsStackEnumerable(), 7);
        }
    }

    [GpuKernel]
    public static void SelectedKernel(int[] data, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = SumSelected(data.AsStackEnumerable().Select(static v => v * 2));
        }
    }

    [GpuKernel]
    public static void SpanKernel(int[] data, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            Span<int> span = data;
            o[0] = SumSpan(span.AsStackEnumerable());
            o[1] = SumPositive(data.AsStackEnumerable(), 0);
        }
    }

    [GpuKernel]
    public static void CountKernel(int[] data, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            Span<int> span = data;
            o[0] = CountTwo(data.AsStackEnumerable(), span.AsStackEnumerable());
        }
    }

    [GpuKernel]
    public static void LocalFunctionKernel(int[] data, int[] o)
    {
        // A local function takes a query as a parameter too
        int Total(StackEnumerable<ArrayEnumerator<int>, int> query, int offset) => query.Sum() + offset;

        if (ThreadIndex.X == 0)
        {
            o[0] = Total(data.AsStackEnumerable(), 100);
        }
    }

    [GpuKernel]
    public static void SharedKernel(int[] data, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = SumInSharedMemory(data.AsStackEnumerable(), 4);
        }
    }
}
