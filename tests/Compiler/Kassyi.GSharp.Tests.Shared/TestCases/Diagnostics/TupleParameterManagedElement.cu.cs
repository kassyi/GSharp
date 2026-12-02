using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// A tuple whose element is a reference type has no device form: GSH0112 at the kernel parameter, once
[SkipSnapshotConsistency("Analyzer test case: TupleParameterDiagnosticsTests")]
public static partial class TupleParameterManagedElementKernels
{
    [GpuKernel]
    public static void NameKernel((int Id, string Name) entry, int[] o)
    {
        o[0] = entry.Id;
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
