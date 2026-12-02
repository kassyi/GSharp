using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// A tuple whose element is a reference type has no device form: GSH0112 at the kernel parameter, once, also when the
// reference type is in a nested tuple
[SkipSnapshotConsistency("Analyzer test case: TupleParameterDiagnosticsTests")]
public static partial class TupleParameterManagedElementKernels
{
    [GpuKernel]
    public static void NameKernel((int Id, string Name) entry, int[] o)
    {
        o[0] = entry.Id;
    }

    [GpuKernel]
    public static void NestedNameKernel(((int Id, string Name) Entry, int Tag) item, int[] o)
    {
        o[0] = item.Tag;
    }

    // A struct field of a tuple type whose elements have a device form is laid out like any other field: no diagnostic
    [GpuKernel]
    public static void HolderKernel(TupleFieldHolder holder, long[] o)
    {
        o[0] = holder.Pair.Left + holder.Pair.Right;
    }
}

public struct TupleFieldHolder
{
    public (int Left, long Right) Pair;
}

// Tuples of eight and fifteen elements end in a Rest of one element (ValueTuple<T>): no diagnostic
[SkipSnapshotConsistency("Analyzer test case: TupleParameterDiagnosticsTests")]
public static partial class TupleParameterLongKernels
{
    [GpuKernel]
    public static void EightKernel((int, int, int, int, int, int, int, int) t, int[] o)
    {
        o[0] = t.Item8;
    }

    [GpuKernel]
    public static void FifteenKernel((int, int, int, int, int, int, int, int, int, int, int, int, int, int, int) t, int[] o)
    {
        o[0] = t.Item15;
    }
}
