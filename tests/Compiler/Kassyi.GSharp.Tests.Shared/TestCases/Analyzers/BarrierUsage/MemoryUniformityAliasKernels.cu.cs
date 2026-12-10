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

public struct AliasMixedSlots
{
    public int[] Other;

    public int[] Mixed { get => Other; set => field = value; }
}

public struct AliasCell
{
    public int X;
}

// A callee whose summary keeps each field apart must leave the memory of every field written when a field may refer
// to the memory of another field: each callee below makes the array it writes by one field the array the caller
// reaches by another (or writes through a pointer), and the caller reads that other field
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

    // An element written through a pointer may be any memory
    [GpuDeviceFunction]
    public static unsafe void FillFirstAndPointer(AliasPairSlots pair, int* pointer)
    {
        pair.First[ThreadIndex.X] = 1;
        pointer[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void PointerElementKernel(AliasPairSlots pair, int* pointer)
    {
        Gpu.SyncThreads();
        FillFirstAndPointer(pair, pointer);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Pointer element
        }

        Gpu.SyncThreads();
    }

    // A reference returned into a field of a struct reached through a pointer
    [GpuDeviceFunction]
    public static ref int Pick(ref int value) => ref value;

    [GpuDeviceFunction]
    public static unsafe void FillFirstAndCell(AliasPairSlots pair, AliasCell* cell)
    {
        pair.First[ThreadIndex.X] = 1;
        Pick(ref cell->X) = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void PointerFieldRefKernel(AliasPairSlots pair, AliasCell* cell)
    {
        Gpu.SyncThreads();
        FillFirstAndCell(pair, cell);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Pointer field ref
        }

        Gpu.SyncThreads();
    }

    // A reference returned into a pointer read from a ref parameter
    [GpuDeviceFunction]
    public static unsafe ref int PointerAt(int* pointer, int index) => ref pointer[index];

    [GpuDeviceFunction]
    public static unsafe void FillFirstAndRefPointer(AliasPairSlots pair, ref int* pointer)
    {
        pair.First[ThreadIndex.X] = 1;
        PointerAt(pointer, ThreadIndex.X) = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void RefPointerArgumentKernel(AliasPairSlots pair, int* pointer)
    {
        Gpu.SyncThreads();
        FillFirstAndRefPointer(pair, ref pointer);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Ref pointer argument
        }

        Gpu.SyncThreads();
    }

    // The caller reads a property whose getter returns the field the callee writes
    [GpuDeviceFunction]
    public static void FillOther(AliasMixedSlots slots)
    {
        slots.Other[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void GetterOfOtherFieldKernel(AliasMixedSlots slots)
    {
        Gpu.SyncThreads();
        FillOther(slots);
        if (slots.Mixed[0] > 0)
        {
            Gpu.SyncThreads(); // Getter of other field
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
}
