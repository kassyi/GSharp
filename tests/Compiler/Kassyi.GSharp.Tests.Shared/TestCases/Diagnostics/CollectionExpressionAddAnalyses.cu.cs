using System.Collections;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// The Add that C# calls for an element of a collection expression is analyzed like a written call of it
public partial struct WritingAddBag : IEnumerable
{
    public int Count;

    // Writes memory through its argument
    [GpuDeviceFunction]
    public void Add(int[] cells)
    {
        cells[ThreadIndex.X] = 1;
        Count++;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public partial struct QuietAddBag : IEnumerable
{
    public int Count;

    [GpuDeviceFunction]
    public void Add(int[] cells)
    {
        Count += cells.Length;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public static partial class CollectionExpressionAddAnalysisKernels
{
    // The Add writes cells; the read under the condition of the barrier meets the barrier again
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WritingAddKernel(int[] cells)
    {
        WritingAddBag bag = [cells];
        if (cells[0] == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void QuietAddKernel(int[] cells)
    {
        QuietAddBag bag = [cells];
        if (cells[0] == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The initializer form of the same Add
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WritingAddInitializerKernel(int[] cells)
    {
        var bag = new WritingAddBag { cells };
        if (cells[0] == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The array is [GpuReadOnly]: the Add writes it
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ReadOnlyElementKernel([GpuReadOnly] int[] r, int[] o)
    {
        WritingAddBag bag = [r];
        o[0] = bag.Count;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ReadOnlyInitializerKernel([GpuReadOnly] int[] r, int[] o)
    {
        var bag = new WritingAddBag { r };
        o[0] = bag.Count;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ReadOnlyQuietKernel([GpuReadOnly] int[] r, int[] o)
    {
        QuietAddBag bag = [r];
        o[0] = bag.Count;
    }

    // The Add of a BCL struct has no device form: the initializer reports it at the element
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UnmappedBclAddKernel(int[] r)
    {
        var bag = new System.Collections.Immutable.ImmutableArray<int> { r.Length };
        r[0] = bag.Length;
    }

    // The Add stores the thread index in the collection, so the condition on what it holds is not uniform
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void VariantAddKernel(int[] cells)
    {
        VariantAddBag bag = [1];
        if (bag.Sum == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }
}

public partial struct VariantAddBag : IEnumerable
{
    public int Sum;

    [GpuDeviceFunction]
    public void Add(int value)
    {
        Sum += ThreadIndex.X + value;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}
