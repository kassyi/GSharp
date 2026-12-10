using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public struct AliasPointerSlots
{
    public int[] First;
    public int[] Second;
}

public struct AliasPointerCell
{
    public int X;
}

// A callee whose summary keeps each field apart must leave the memory of every field written when it writes memory the
// analysis reaches through a pointer, a span or a tuple: each callee below writes such memory, and the caller reads
// Second
public static partial class MemoryUniformityAliasPointerKernels
{
    // An element written through a pointer may be any memory
    [GpuDeviceFunction]
    public static unsafe void FillFirstAndPointer(AliasPointerSlots pair, int* pointer)
    {
        pair.First[ThreadIndex.X] = 1;
        pointer[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void PointerElementKernel(AliasPointerSlots pair, int* pointer)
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
    public static unsafe void FillFirstAndCell(AliasPointerSlots pair, AliasPointerCell* cell)
    {
        pair.First[ThreadIndex.X] = 1;
        Pick(ref cell->X) = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void PointerFieldRefKernel(AliasPointerSlots pair, AliasPointerCell* cell)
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
    public static unsafe void FillFirstAndRefPointer(AliasPointerSlots pair, ref int* pointer)
    {
        pair.First[ThreadIndex.X] = 1;
        PointerAt(pointer, ThreadIndex.X) = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void RefPointerArgumentKernel(AliasPointerSlots pair, int* pointer)
    {
        Gpu.SyncThreads();
        FillFirstAndRefPointer(pair, ref pointer);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Ref pointer argument
        }

        Gpu.SyncThreads();
    }

    // A span built over a pointer may be any memory
    [GpuDeviceFunction]
    public static unsafe void FillFirstAndSpanOverPointer(AliasPointerSlots pair, int* pointer)
    {
        pair.First[ThreadIndex.X] = 1;
        var span = new System.Span<int>(pointer, 64);
        span[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void SpanOverPointerKernel(AliasPointerSlots pair, int* pointer)
    {
        Gpu.SyncThreads();
        FillFirstAndSpanOverPointer(pair, pointer);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Span over pointer
        }

        Gpu.SyncThreads();
    }

    // A span built over a field's array
    [GpuDeviceFunction]
    public static void FillFirstAndSpanOverSecond(AliasPointerSlots pair)
    {
        pair.First[ThreadIndex.X] = 1;
        var span = new System.Span<int>(pair.Second);
        span[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SpanOverFieldKernel(AliasPointerSlots pair)
    {
        Gpu.SyncThreads();
        FillFirstAndSpanOverSecond(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Span over field
        }

        Gpu.SyncThreads();
    }

    // An element written through an integer converted to a pointer may be any memory
    [GpuDeviceFunction]
    public static unsafe void FillFirstAndAddress(AliasPointerSlots pair, nint address)
    {
        pair.First[ThreadIndex.X] = 1;
        ((int*)address)[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void AddressElementKernel(AliasPointerSlots pair, nint address)
    {
        Gpu.SyncThreads();
        FillFirstAndAddress(pair, address);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Address element
        }

        Gpu.SyncThreads();
    }

    // A reference returned into a pointer passed by in
    [GpuDeviceFunction]
    public static unsafe ref int PointerAtIn(in int* pointer, int index) => ref pointer[index];

    [GpuDeviceFunction]
    public static unsafe void FillFirstAndInPointer(AliasPointerSlots pair, int* pointer)
    {
        pair.First[ThreadIndex.X] = 1;
        PointerAtIn(in pointer, ThreadIndex.X) = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void InPointerArgumentKernel(AliasPointerSlots pair, int* pointer)
    {
        Gpu.SyncThreads();
        FillFirstAndInPointer(pair, pointer);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // In pointer argument
        }

        Gpu.SyncThreads();
    }

    // A write through an integer converted to a pointer and dereferenced, which alone may reach Second
    [GpuDeviceFunction]
    public static unsafe void WriteDereferencedAddress(AliasPointerSlots pair, nint address)
    {
        *(int*)address = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void AddressDereferenceKernel(AliasPointerSlots pair, nint address)
    {
        Gpu.SyncThreads();
        WriteDereferencedAddress(pair, address);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Address dereference
        }

        Gpu.SyncThreads();
    }

    // A span built over an element of Second passed by reference
    [GpuDeviceFunction]
    public static void FillFirstAndSpanOverElement(AliasPointerSlots pair)
    {
        pair.First[ThreadIndex.X] = 1;
        var span = new System.Span<int>(ref pair.Second[0]);
        span[0] = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SpanOverElementKernel(AliasPointerSlots pair)
    {
        Gpu.SyncThreads();
        FillFirstAndSpanOverElement(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Span over element
        }

        Gpu.SyncThreads();
    }

    // The same through MemoryMarshal.CreateSpan
    [GpuDeviceFunction]
    public static void FillFirstAndCreatedSpan(AliasPointerSlots pair)
    {
        pair.First[ThreadIndex.X] = 1;
        var span = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref pair.Second[0], 1);
        span[0] = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void CreatedSpanKernel(AliasPointerSlots pair)
    {
        Gpu.SyncThreads();
        FillFirstAndCreatedSpan(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Created span over element
        }

        Gpu.SyncThreads();
    }

    // A tuple that holds a field's array
    [GpuDeviceFunction]
    public static void FillThroughTuple(AliasPointerSlots pair)
    {
        var tuple = (pair.Second, 0);
        tuple.Item1[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void TupleOfFieldKernel(AliasPointerSlots pair)
    {
        Gpu.SyncThreads();
        FillThroughTuple(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Tuple of field
        }

        Gpu.SyncThreads();
    }

    // A span over a pointer alone written: memory the callee does not name, also Second
    [GpuDeviceFunction]
    public static unsafe void WriteSpanOverPointer(AliasPointerSlots pair, int* pointer)
    {
        var span = new System.Span<int>(pointer, 64);
        span[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void SpanOverPointerOnlyKernel(AliasPointerSlots pair, int* pointer)
    {
        Gpu.SyncThreads();
        WriteSpanOverPointer(pair, pointer);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Span over pointer only
        }

        Gpu.SyncThreads();
    }

    // A span over a field's array passed straight to a callee that writes it
    [GpuDeviceFunction]
    public static void StoreAtSpan(System.Span<int> span)
    {
        span[ThreadIndex.X] = 1;
    }

    [GpuDeviceFunction]
    public static void StoreAtSpanOverSecond(AliasPointerSlots pair)
    {
        StoreAtSpan(new System.Span<int>(pair.Second));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SpanArgumentKernel(AliasPointerSlots pair)
    {
        Gpu.SyncThreads();
        StoreAtSpanOverSecond(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Span argument
        }

        Gpu.SyncThreads();
    }

    // A span built over a conditional reference to an element of First or Second, after a write of First
    [GpuDeviceFunction]
    public static void FillSpanOverConditionalElement(AliasPointerSlots pair, bool flag)
    {
        pair.First[ThreadIndex.X] = 1;
        var span = new System.Span<int>(ref flag ? ref pair.First[0] : ref pair.Second[0]);
        span[0] = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SpanOverConditionalElementKernel(AliasPointerSlots pair, bool flag)
    {
        Gpu.SyncThreads();
        FillSpanOverConditionalElement(pair, flag);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Span over conditional element
        }

        Gpu.SyncThreads();
    }

    // The same without the write of First
    [GpuDeviceFunction]
    public static void FillSpanOverConditionalElementOnly(AliasPointerSlots pair, bool flag)
    {
        var span = new System.Span<int>(ref flag ? ref pair.First[0] : ref pair.Second[0]);
        span[0] = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SpanOverConditionalElementOnlyKernel(AliasPointerSlots pair, bool flag)
    {
        Gpu.SyncThreads();
        FillSpanOverConditionalElementOnly(pair, flag);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Span over conditional element only
        }

        Gpu.SyncThreads();
    }

    // The same through MemoryMarshal.CreateSpan, after a write of First
    [GpuDeviceFunction]
    public static void FillCreatedSpanOverConditionalElement(AliasPointerSlots pair, bool flag)
    {
        pair.First[ThreadIndex.X] = 1;
        var span = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(
            ref flag ? ref pair.First[0] : ref pair.Second[0], 1);
        span[0] = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void CreatedSpanOverConditionalElementKernel(AliasPointerSlots pair, bool flag)
    {
        Gpu.SyncThreads();
        FillCreatedSpanOverConditionalElement(pair, flag);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Created span over conditional element
        }

        Gpu.SyncThreads();
    }

    // The same through MemoryMarshal.CreateSpan without the write of First
    [GpuDeviceFunction]
    public static void FillCreatedSpanOverConditionalElementOnly(AliasPointerSlots pair, bool flag)
    {
        var span = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(
            ref flag ? ref pair.First[0] : ref pair.Second[0], 1);
        span[0] = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void CreatedSpanOverConditionalElementOnlyKernel(AliasPointerSlots pair, bool flag)
    {
        Gpu.SyncThreads();
        FillCreatedSpanOverConditionalElementOnly(pair, flag);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Created span over conditional element only
        }

        Gpu.SyncThreads();
    }

    // A span built over a ref local bound to a conditional reference
    [GpuDeviceFunction]
    public static void FillSpanOverConditionalRefLocal(AliasPointerSlots pair, bool flag)
    {
        ref var element = ref flag ? ref pair.First[0] : ref pair.Second[0];
        var span = new System.Span<int>(ref element);
        span[0] = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SpanOverConditionalRefLocalKernel(AliasPointerSlots pair, bool flag)
    {
        Gpu.SyncThreads();
        FillSpanOverConditionalRefLocal(pair, flag);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Span over conditional ref local
        }

        Gpu.SyncThreads();
    }

    // A span built over an element of a conditional reference to First or Second
    [GpuDeviceFunction]
    public static void FillSpanOverElementOfConditionalArray(AliasPointerSlots pair, bool flag)
    {
        var span = new System.Span<int>(ref (flag ? ref pair.First : ref pair.Second)[0]);
        span[0] = ThreadIndex.X;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SpanOverElementOfConditionalArrayKernel(AliasPointerSlots pair, bool flag)
    {
        Gpu.SyncThreads();
        FillSpanOverElementOfConditionalArray(pair, flag);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Span over element of conditional array
        }

        Gpu.SyncThreads();
    }
}
