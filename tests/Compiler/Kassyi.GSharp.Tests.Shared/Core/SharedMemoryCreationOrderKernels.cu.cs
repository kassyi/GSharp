// ReSharper disable All
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// A <c>SharedMemory&lt;T&gt;</c> creation passed as an argument beside an argument that may throw (#2295). The call keeps
/// the C# order of evaluation by holding every argument in a temporary, and the temporary of the creation is the pointer
/// to its memory.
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
}
