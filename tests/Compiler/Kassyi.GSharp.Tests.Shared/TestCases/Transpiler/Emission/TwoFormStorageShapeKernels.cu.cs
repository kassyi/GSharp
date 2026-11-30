#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Emission;

public static partial class TwoFormStorageShapeKernels
{
    [GpuDeviceFunction]
    public static void ReadLane(out int value)
    {
        value = ThreadIndex.X;
    }

    [GpuDeviceFunction]
    public static void WriteLane(SharedMemory<int> memory)
    {
        memory[0] = ThreadIndex.X;
    }

    // An in parameter gives the kernel a by-value and a by-address CUDA form; each form numbers its two discard
    // storages from 0
    [GpuKernel]
    public static void TwoDiscardsKernel(in int value, int[] output)
    {
        ReadLane(out _);
        ReadLane(out _);
        output[0] = value;
    }

    // The same for two SharedMemory<T> creations lifted in front of their statements
    [GpuKernel]
    public static void TwoSharedMemoryLiftsKernel(in int value, int[] output)
    {
        WriteLane(new SharedMemory<int>(4));
        WriteLane(new SharedMemory<int>(4));
        output[0] = value;
    }
}
