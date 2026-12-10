#nullable enable
using System;
using System.Runtime.InteropServices;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Which overlapping arguments the CUDA launcher still refuses: the ones that a kernel can write through. The layouts of
/// converted elements decide on CUDA only (the CPU layout of the element type is the host one), so these checks have no
/// CPU counterpart.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public sealed class ReadOnlyOverlapGroupingTests
{
    private static float[] FloatBacking(int length)
    {
        var values = new float[length];
        for (var i = 0; i < length; i++)
        {
            values[i] = i + 1;
        }

        return values;
    }

    // An [In] view is copied in only, yet the kernel writes it and reads the write through the other view
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_InConvertedViewsOffElementBoundaries_ThrowsNotElementBoundaries()
    {
        CudaCapability.EnsureGpuAvailable();
        float[] backing = FloatBacking(8);
        var observed = new float[1];

        var exception = Assert.Throws<NotSupportedException>(() =>
            MarshalingOverlapDifferentialKernels.LaunchInConvertedSlicesKernel(
                MemoryMarshal.Cast<float, DiffVec2Padded>(backing.AsSpan(0, 6)),
                MemoryMarshal.Cast<float, DiffVec2Padded>(backing.AsSpan(1, 6)),
                observed,
                blockDimX: 1));

        Assert.Contains("element boundaries", exception.Message, StringComparison.Ordinal);
        Assert.Contains("never share a copy", exception.Message, StringComparison.Ordinal);
    }

    // The writable view overlaps both read-only views, so they are one group with it and share its layout
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_WritableConvertedViewReachingTwoReadOnlyViews_ThrowsNotElementBoundaries()
    {
        CudaCapability.EnsureGpuAvailable();
        float[] backing = FloatBacking(8);
        var observed = new float[2];

        var exception = Assert.Throws<NotSupportedException>(() =>
            MarshalingOverlapDifferentialKernels.LaunchWritablePaddedViewBesideReadOnlyViewsKernel(
                MemoryMarshal.Cast<float, DiffVec2Padded>(backing.AsSpan(0, 6)),
                MemoryMarshal.Cast<float, DiffVec2Padded>(backing.AsSpan(1, 6)),
                MemoryMarshal.Cast<float, DiffVec2Padded>(backing.AsSpan(0, 6)),
                observed,
                blockDimX: 1));

        Assert.Contains("element boundaries", exception.Message, StringComparison.Ordinal);
    }

    // The kernel pins a read-only view that a struct holds and writes through the pointer. The held view is compared as a
    // writable one, so the read-only span of the same memory shares its copy and reads the write (C# reads 99, 99). The
    // managed and native paths are not part of this check: they give the held read-only view a copy of its own.
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_PinnedHeldReadOnlyMemory_WriteIsReadThroughTheOverlappingReadOnlySpan()
    {
        CudaCapability.EnsureGpuAvailable();
        int[] backing = [1, 2, 3, 4, 5, 6];
        var bag = new DiffReadOnlyIntMemoryBag { Data = backing.AsMemory(1, 4) };
        var observed = new int[2];

        MarshalingFieldOverlapDifferentialKernels.LaunchFixedWriteHeldReadOnlyMemoryKernel(
            bag, backing.AsSpan(0, 4), observed, blockDimX: 1);

        Assert.Equal([99, 99], observed);
    }

    // The same write made by a property getter of the struct that the kernel reads (C# reads 99, 99): a property with a body
    // is a call, so the kernel is no proof that the held view is only read
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_HeldReadOnlyMemoryPinnedByAPropertyGetter_WriteIsReadThroughTheOverlappingReadOnlySpan()
    {
        CudaCapability.EnsureGpuAvailable();
        int[] backing = [1, 2, 3, 4, 5, 6];
        var bag = new DiffPinningMemoryBag { Data = backing.AsMemory(1, 4) };
        var observed = new int[2];

        MarshalingFieldOverlapDifferentialKernels.LaunchPropertyGetterPinKernel(
            bag, backing.AsSpan(0, 4), observed, blockDimX: 1);

        Assert.Equal([99, 99], observed);
    }

    // The same through a partial property: the call binds to the defining part that has no body (C# reads 99, 99)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Launch_HeldReadOnlyMemoryPinnedByAPartialPropertyGetter_WriteIsReadThroughTheOverlappingReadOnlySpan()
    {
        CudaCapability.EnsureGpuAvailable();
        int[] backing = [1, 2, 3, 4, 5, 6];
        var bag = new DiffPartialPinningMemoryBag { Data = backing.AsMemory(1, 4) };
        var observed = new int[2];

        MarshalingFieldOverlapDifferentialKernels.LaunchPartialPropertyPinKernel(
            bag, backing.AsSpan(0, 4), observed, blockDimX: 1);

        Assert.Equal([99, 99], observed);
    }
}
