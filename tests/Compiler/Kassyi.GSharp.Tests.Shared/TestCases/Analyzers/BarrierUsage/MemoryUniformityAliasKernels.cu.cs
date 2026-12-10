using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public struct AliasPairSlots
{
    public int[] First;
    public int[] Second;

    public AliasPairSlots(int[] first, int[] second)
    {
        First = first;
        Second = second;
    }

    public void PointFirstAtSecond()
    {
        First = Second;
    }

    public void FillFirst()
    {
        First[ThreadIndex.X] = 1;
    }
}

public struct AliasViewSlots
{
    public int[] Data;

    public AliasViewSlots(int[] data)
    {
        Data = data;
    }
}

// A callee whose summary keeps each field apart must leave the memory of every field written when a field may refer
// to the memory of another field: each callee below makes the array it writes by one field the array the caller
// reaches by another, and the caller reads that other field. The method that makes the alias (or whose callee makes
// it in a struct passed by ref) also writes both fields from then on
public static partial class MemoryUniformityAliasKernels
{
    // Through a ref parameter: the callee repoints First and writes Second, the caller reads First
    [GpuDeviceFunction]
    public static void PointFirstThenFillSecond(ref AliasPairSlots pair)
    {
        pair.First = pair.Second;
        pair.Second[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void RefRepointKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        PointFirstThenFillSecond(ref pair);
        if (pair.First[0] > 0)
        {
            Gpu.SyncThreads(); // Ref repoint
        }

        Gpu.SyncThreads();
    }

    // A struct built by a constructor from a field's array, written through its own field
    [GpuDeviceFunction]
    public static void FillThroughView(AliasPairSlots pair)
    {
        var view = new AliasViewSlots(pair.Second);
        view.Data[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ConstructedViewKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        FillThroughView(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Constructed view
        }

        Gpu.SyncThreads();
    }

    // The struct assigned whole from a constructor, then written by First
    [GpuDeviceFunction]
    public static void RebuildThenFillFirst(AliasPairSlots pair)
    {
        pair = new AliasPairSlots(pair.Second, pair.Second);
        pair.First[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void RebuiltStructKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        RebuildThenFillFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Rebuilt struct
        }

        Gpu.SyncThreads();
    }

    // A callee of the callee repoints First through ref
    [GpuDeviceFunction]
    public static void PointFirstAtSecond(ref AliasPairSlots pair)
    {
        pair.First = pair.Second;
    }

    [GpuDeviceFunction]
    public static void RepointByRefThenFillFirst(AliasPairSlots pair)
    {
        PointFirstAtSecond(ref pair);
        pair.First[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void NestedRefRepointKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        RepointByRefThenFillFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Nested ref repoint
        }

        Gpu.SyncThreads();
    }

    // A member of the struct repoints its own field
    [GpuDeviceFunction]
    public static void RepointByMemberThenFillFirst(AliasPairSlots pair)
    {
        pair.PointFirstAtSecond();
        pair.First[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void MemberRepointKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        RepointByMemberThenFillFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Member repoint
        }

        Gpu.SyncThreads();
    }

    // A struct built from a field's array passed straight to a callee that writes it
    [GpuDeviceFunction]
    public static void FillView(AliasViewSlots view)
    {
        view.Data[ThreadIndex.X] = 1;
    }

    [GpuDeviceFunction]
    public static void PassViewOfSecond(AliasPairSlots pair)
    {
        FillView(new AliasViewSlots(pair.Second));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void PassedViewKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        PassViewOfSecond(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Passed view
        }

        Gpu.SyncThreads();
    }

    // A struct built from a field's array by a factory
    [GpuDeviceFunction]
    public static AliasViewSlots MakeView(int[] data) => new AliasViewSlots { Data = data };

    [GpuDeviceFunction]
    public static void FillFactoryView(AliasPairSlots pair)
    {
        var view = MakeView(pair.Second);
        view.Data[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void FactoryViewKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        FillFactoryView(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Factory view
        }

        Gpu.SyncThreads();
    }

    // A deconstruction that swaps the fields, in a callee of the callee through ref
    [GpuDeviceFunction]
    public static void SwapFields(ref AliasPairSlots pair)
    {
        (pair.First, pair.Second) = (pair.Second, pair.First);
    }

    [GpuDeviceFunction]
    public static void SwapThenFillFirst(AliasPairSlots pair)
    {
        SwapFields(ref pair);
        pair.First[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SwappedFieldsKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        SwapThenFillFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Swapped fields
        }

        Gpu.SyncThreads();
    }

    // A field passed by reference to a callee that assigns it another field's array
    [GpuDeviceFunction]
    public static void Replace(ref int[] target, int[] source)
    {
        target = source;
    }

    [GpuDeviceFunction]
    public static void ReplaceThenFillFirst(AliasPairSlots pair)
    {
        Replace(ref pair.First, pair.Second);
        pair.First[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReplacedByRefKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        ReplaceThenFillFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Replaced by ref
        }

        Gpu.SyncThreads();
    }

    // Not reported: a member of the struct that only writes First leaves Second as it was
    [GpuDeviceFunction]
    public static void FillFirstByMember(AliasPairSlots pair)
    {
        pair.FillFirst();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void MemberWritesOneFieldKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        FillFirstByMember(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Not reported: the member writes First only
        }

        Gpu.SyncThreads();
    }

    // Not reported: a readonly member that writes First
    [GpuDeviceFunction]
    public static void FillFirstByReadonlyMember(AliasReadonlyPair pair)
    {
        pair.FillFirst();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReadonlyMemberWritesOneFieldKernel(AliasReadonlyPair pair)
    {
        Gpu.SyncThreads();
        FillFirstByReadonlyMember(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Not reported: the readonly member writes First only
        }

        Gpu.SyncThreads();
    }

    // Not reported: First passed by value to a function that writes its elements
    [GpuDeviceFunction]
    public static void StoreAt(int[] data)
    {
        data[ThreadIndex.X] = 1;
    }

    [GpuDeviceFunction]
    public static void StoreAtFirst(AliasPairSlots pair)
    {
        StoreAt(pair.First);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void FieldPassedByValueKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        StoreAtFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Not reported: the callee writes First only
        }

        Gpu.SyncThreads();
    }

    // Not reported: the struct passed by ref to a function that writes elements of First
    [GpuDeviceFunction]
    public static void FillFirstByRef(ref AliasPairSlots pair)
    {
        pair.First[ThreadIndex.X] = 1;
    }

    [GpuDeviceFunction]
    public static void PassByRefToFillFirst(AliasPairSlots pair)
    {
        FillFirstByRef(ref pair);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void StructPassedByRefKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        PassByRefToFillFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Not reported: the callee writes First only
        }

        Gpu.SyncThreads();
    }

    // A constructor of a struct without memory that repoints the fields of a ref argument
    [GpuDeviceFunction]
    public static void RepointByConstructorThenFillFirst(AliasPairSlots pair)
    {
        var marker = new AliasMarker(ref pair);
        pair.First[ThreadIndex.X] = marker.Count;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ConstructorRepointKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        RepointByConstructorThenFillFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Constructor repoints
        }

        Gpu.SyncThreads();
    }

    // The alias a callee makes through ref holds in the caller's flow: a write of First after it writes Second, which
    // the same method then reads
    [GpuDeviceFunction]
    public static void AliasFirstToSecond(ref AliasPairSlots pair)
    {
        pair.First = pair.Second;
    }

    [GpuDeviceFunction]
    public static void FillFirstOnly(AliasPairSlots pair)
    {
        pair.First[ThreadIndex.X] = 1;
    }

    [GpuDeviceFunction]
    public static void AliasThenBranchOnSecond(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        AliasFirstToSecond(ref pair);
        FillFirstOnly(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Alias through ref in a callee
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void AliasInCalleeFlowKernel(AliasPairSlots pair)
    {
        AliasThenBranchOnSecond(pair);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void AliasInKernelFlowKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        AliasFirstToSecond(ref pair);
        FillFirstOnly(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Alias through ref in the kernel
        }

        Gpu.SyncThreads();
    }

    // The method's own alias holds in its flow
    [GpuDeviceFunction]
    public static void OwnAliasThenBranchOnSecond(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        pair.First = pair.Second;
        FillFirstOnly(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Own alias
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void OwnAliasFlowKernel(AliasPairSlots pair)
    {
        OwnAliasThenBranchOnSecond(pair);
    }

    // A member that repoints the fields of its receiver does not keep them apart, so every field of the struct may
    // alias in the caller's flow
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReceiverRepointFlowKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        pair.PointFirstAtSecond();
        FillFirstOnly(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Receiver repoints in the kernel
        }

        Gpu.SyncThreads();
    }

    // A callee that returns the struct with a field repointed: every field of the struct it returns may alias in the
    // caller's flow, assigned back to the parameter or to a new local
    [GpuDeviceFunction]
    public static AliasPairSlots ReturnFirstAtSecond(AliasPairSlots pair)
    {
        pair.First = pair.Second;
        return pair;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReturnedRepointFlowKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        pair = ReturnFirstAtSecond(pair);
        FillFirstOnly(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Returned repointed, assigned back
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReturnedRepointLocalFlowKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        var repointed = ReturnFirstAtSecond(pair);
        FillFirstOnly(repointed);
        if (repointed.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Returned repointed, into a local
        }

        Gpu.SyncThreads();
    }

    // A field passed by ref to a callee that assigns it another field's array, in the method that then writes First
    // and reads Second
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReplacedByRefFlowKernel(AliasPairSlots pair)
    {
        Gpu.SyncThreads();
        Replace(ref pair.First, pair.Second);
        FillFirstOnly(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Replaced by ref in the kernel
        }

        Gpu.SyncThreads();
    }
}

public readonly struct AliasReadonlyPair
{
    public readonly int[] First;
    public readonly int[] Second;

    public void FillFirst()
    {
        First[ThreadIndex.X] = 1;
    }
}

public struct AliasMarker
{
    public int Count;

    public AliasMarker(ref AliasPairSlots pair)
    {
        pair.First = pair.Second;
        Count = 1;
    }
}
