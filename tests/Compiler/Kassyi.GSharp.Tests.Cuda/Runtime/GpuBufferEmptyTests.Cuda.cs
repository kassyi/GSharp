using System.Runtime.CompilerServices;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Runtime.Interop;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// An empty <see cref="GpuBuffer{T}"/> owns an allocation of its own (so that two of them are two arrays on the device),
/// and disposing it or finalizing it frees that allocation.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class GpuBufferEmptyTests
{
    private const int Count = 4000;

    private static long FreeBytes()
    {
        CudaException.ThrowIfError(CudaDriverApi.cuMemGetInfo_v2(out var free, out _));
        return free;
    }

    // The cost of Count empty buffers that are alive, the yardstick for what a leak of them would show
    private static long CostOfHeldBuffers()
    {
        var before = FreeBytes();
        var held = new GpuBuffer<int>[Count];
        for (var i = 0; i < Count; i++)
        {
            held[i] = new GpuBuffer<int>(0);
        }

        var cost = before - FreeBytes();
        foreach (var buffer in held)
        {
            buffer.Dispose();
        }

        return cost;
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_ManyEmptyBuffers_GivesTheirAllocationsBack()
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        var cost = CostOfHeldBuffers();
        Assert.True(cost > 0, "Count live empty buffers must take device memory, or this test measures nothing");

        var before = FreeBytes();
        for (var i = 0; i < Count; i++)
        {
            new GpuBuffer<int>(0).Dispose();
        }

        var leaked = before - FreeBytes();
        Assert.True(leaked < cost / 4, $"{leaked} bytes were not given back (Count live buffers take {cost})");
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Finalizer_ManyEmptyBuffersNeverDisposed_GivesTheirAllocationsBack()
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        var cost = CostOfHeldBuffers();
        Assert.True(cost > 0, "Count live empty buffers must take device memory, or this test measures nothing");

        var before = FreeBytes();
        AbandonEmptyBuffers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var leaked = before - FreeBytes();
        Assert.True(leaked < cost / 4, $"{leaked} bytes were not given back (Count live buffers take {cost})");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AbandonEmptyBuffers()
    {
        for (var i = 0; i < Count; i++)
        {
            _ = new GpuBuffer<int>(0);
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Constructor_EmptyBuffer_HasAnAddressOfItsOwn()
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var first = new GpuBuffer<int>(0);
        using var second = new GpuBuffer<int>(0);

        Assert.NotEqual(IntPtr.Zero, first.DevicePointer);
        Assert.NotEqual(first.DevicePointer, second.DevicePointer);
        Assert.Equal(0, first.Length);
    }
}
