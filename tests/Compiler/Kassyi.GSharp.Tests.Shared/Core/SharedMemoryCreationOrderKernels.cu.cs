// ReSharper disable All
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// A <c>SharedMemory&lt;T&gt;</c> creation passed as an argument beside an argument that may throw (#2295). The call
/// keeps the C# order of evaluation by holding every argument in a temporary, and the temporary of the creation is the
/// pointer to its memory.
/// </summary>
public static partial class SharedMemoryCreationOrderKernels
{
    [GpuDeviceFunction]
    public static int StoreAndLoad(SharedMemory<int> cells, int index, int value)
    {
        cells[index] = value;
        return cells[index];
    }

    [GpuDeviceFunction]
    public static int StoreAndLoadLast(int index, int value, SharedMemory<int> cells)
    {
        cells[index] = value;
        return cells[index];
    }

    [GpuKernel]
    public static void CreationBesideThrowingArgumentKernel(int[] output, int[] d)
    {
        int tid = ThreadIndex.X;
        output[tid] = StoreAndLoad(new SharedMemory<int>(8), tid, 100 / d[tid]);
    }

    [GpuKernel]
    public static void CreationAfterThrowingArgumentKernel(int[] output, int[] d)
    {
        int tid = ThreadIndex.X;
        output[tid] = StoreAndLoadLast(tid, 100 / d[tid], new SharedMemory<int>(8));
    }

    [GpuKernel]
    public static void DynamicCreationBesideThrowingArgumentKernel(int[] output, int[] d, int count)
    {
        int tid = ThreadIndex.X;
        output[tid] = StoreAndLoad(new SharedMemory<int>(count), tid, 100 / d[tid]);
    }

    [GpuDeviceFunction]
    public static int Rebind(ref SharedMemory<int> target, SharedMemory<int> source, int index)
    {
        target = source;
        return index;
    }

    /// <summary>
    /// The receiver is a by-value <c>this SharedMemory&lt;T&gt;</c>, read before the argument rebinds it through
    /// <c>ref</c>: C# calls <c>At</c> on the memory <c>o</c> held first, so each thread reads back its own 200 + tid.
    /// </summary>
    [GpuKernel]
    public static void ReceiverReboundByArgumentKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var o = new SharedMemory<int>(8);
        a[tid] = 100 + tid;
        o[tid] = 200 + tid;
        output[tid] = o.At(Rebind(ref o, a, tid));
    }
}

// Internal: the generator snapshot compiles this file against the test assembly, where a public extension method of the
// same name would make the calls ambiguous (CS0121)
internal static partial class SharedMemoryCreationOrderExtensions
{
    [GpuDeviceFunction]
    public static int At(this SharedMemory<int> memory, int index) => memory[index];
}
