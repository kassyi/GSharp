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
        float[] backing = FloatBacking(8);
        var observed = new float[1];

        var exception = Assert.Throws<NotSupportedException>(() =>
            MarshalingOverlapDifferentialKernels.LaunchInConvertedSlicesKernel(
                MemoryMarshal.Cast<float, DiffVec2Padded>(backing.AsSpan(0, 6)),
                MemoryMarshal.Cast<float, DiffVec2Padded>(backing.AsSpan(1, 6)),
                observed,
                blockDimX: 1));

        Assert.Contains("element boundaries", exception.Message, StringComparison.Ordinal);
        Assert.Contains("only reads are copied apart", exception.Message, StringComparison.Ordinal);
    }

    // The writable view overlaps both read-only views, so they are one group with it and share its layout
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_WritableConvertedViewReachingTwoReadOnlyViews_ThrowsNotElementBoundaries()
    {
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
}
