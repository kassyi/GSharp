// ReSharper disable All
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// A <c>SharedMemory&lt;T&gt;</c> passed by <c>in</c>, <c>ref readonly</c> or <c>ref</c>, and a local that is passed by
/// <c>ref</c>, assigned again or aliased by a <c>ref</c> local (#2406, #2123). <c>SharedMemory&lt;T&gt;</c> is a
/// <c>readonly ref struct</c>, so an <c>in</c> parameter can still write the elements of the memory it holds. Each
/// thread writes and reads its own element, so no barrier is needed.
/// </summary>
public static partial class SharedMemoryRefFormsKernels
{
    [GpuDeviceFunction]
    public static void StoreThroughIn(in SharedMemory<int> memory, int index, int value)
    {
        memory[index] = value;
    }

    [GpuDeviceFunction]
    public static void StoreThroughRefReadOnly(ref readonly SharedMemory<int> memory, int index, int value)
    {
        memory[index] = value;
    }

    [GpuDeviceFunction]
    public static ref readonly SharedMemory<int> PickReadOnly(in SharedMemory<int> memory) => ref memory;

    [GpuDeviceFunction]
    public static int StoreAndLoadThroughIn(in SharedMemory<int> memory, int index, int value)
    {
        memory[index] = value;
        return memory[index];
    }

    // The in parameter and the ref parameter are the same variable: after the assignment, in sees the new memory
    [GpuDeviceFunction]
    public static void AssignThenStoreThroughIn(in SharedMemory<int> read, ref SharedMemory<int> write,
        SharedMemory<int> other, int index)
    {
        write = other;
        read[index] = 7;
    }

    [GpuDeviceFunction]
    public static void PickRef(SharedMemory<int> a, ref SharedMemory<int> result)
    {
        result = a;
    }

    [GpuKernel]
    public static void InElementWriteKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        StoreThroughIn(in s, tid, tid + 1);
        output[tid] = s[tid];
    }

    // A count that is not a C# constant: the memory is placed in the launch's dynamic shared memory on CUDA
    [GpuKernel]
    public static void InElementWriteDynamicKernel(int[] output, int count)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(count);
        StoreThroughIn(in s, tid, tid + 1);
        output[tid] = s[tid];
    }

    // A creation passed as an in argument is a temporary that the call takes the address of
    [GpuKernel]
    public static void InCreationArgumentKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        output[tid] = StoreAndLoadThroughIn(new SharedMemory<int>(8), tid, tid + 51);
    }

    // The local lives across the barrier, so the CPU state machine keeps it in its frame
    [GpuKernel]
    public static void InFrameLocalKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        Gpu.SyncThreads();
        StoreThroughIn(in s, tid, tid + 41);
        output[tid] = s[tid];
    }

    // The element of the memory that a ref readonly return gives back is written
    [GpuKernel]
    public static void RefReadOnlyReturnElementWriteKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        PickReadOnly(in s)[tid] = tid + 61;
        output[tid] = s[tid];
    }

    [GpuKernel]
    public static void InWithoutKeywordKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        StoreThroughIn(s, tid, tid + 11);
        output[tid] = s[tid];
    }

    [GpuKernel]
    public static void RefReadOnlyElementWriteKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        StoreThroughRefReadOnly(in s, tid, tid + 21);
        output[tid] = s[tid];
    }

    [GpuKernel]
    public static void InAndRefOfOneLocalKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        var other = new SharedMemory<int>(8);
        AssignThenStoreThroughIn(in s, ref s, other, tid);
        output[tid] = other[tid];
    }

    [GpuKernel]
    public static void StaticLocalRefKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var o = new SharedMemory<int>(8);
        PickRef(a, ref o);
        o[tid] = tid + 1;
        output[tid] = a[tid];
    }

    [GpuKernel]
    public static void DynamicLocalRefKernel(int[] output, int count)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(count);
        var o = new SharedMemory<int>(count);
        PickRef(a, ref o);
        o[tid] = tid + 1;
        output[tid] = a[tid];
    }

    // pick != 0: o is a; otherwise o stays its own memory and a keeps what it held
    [GpuKernel]
    public static void StaticLocalReassignedKernel(int[] output, int pick)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var o = new SharedMemory<int>(8);
        a[tid] = 100 + tid;
        if (pick != 0)
        {
            o = a;
        }

        o[tid] = tid + 1;
        output[tid] = a[tid];
    }

    [GpuKernel]
    public static void StaticLocalRefLocalKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var o = new SharedMemory<int>(8);
        ref var r = ref o;
        r = a;
        o[tid] = tid + 1;
        output[tid] = a[tid];
    }
}
