#nullable enable
using System;
using System.Linq;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;
using Kassyi.GSharp.Runtime;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryLimitKernels"/> on CUDA and on both CPU paths, native and managed (#544). A dynamic
/// declaration is placed in the <c>sharedMemBytes</c> of the launch with the CUDA rules (each region aligned to 16
/// bytes); a launch that does not give it enough throws <see cref="ArgumentOutOfRangeException"/> on the CPU paths, where
/// CUDA traps. Static declarations are not counted, and the CPU paths have no limit of their own on bytes or declarations.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public partial class SharedMemoryLimitTests : TranspilerTestBase
{
    private const string LimitMessage = "G#: dynamic shared memory exceeds sharedMemBytes";

    private const string NegativeCountMessage = "G#: the count of a shared memory declaration is negative";

    // A negative count is reported as such on every path, before anything is placed, with the same exception (#1790);
    // the CPU paths add the count and the declaration. CUDA runs these cells too: every thread computes the same count,
    // records the error and exits (sm_70 and later), so the launch ends without a fault and the process goes on
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false, -1, false)]
    [InlineData(false, -1, true)]
    [InlineData(false, int.MinValue, false)]
    [InlineData(false, int.MinValue, true)]
    [InlineData(true, -1, false)]
    [InlineData(true, -1, true)]
    [InlineData(true, int.MinValue, false)]
    [InlineData(true, int.MinValue, true)]
    public void DynamicDeclaration_NegativeCount_ThrowsAndProcessContinues(
        bool forceManaged,
        int count,
        bool withBarrier)
    {
        var output = new int[32];

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Run(forceManaged, () => Launch(withBarrier, output, count, sharedMemBytes: 128)));

        Assert.Contains(NegativeCountMessage, exception.Message);
        if (!IsCudaDialect)
        {
            Assert.Contains($"{NegativeCountMessage} ({count}, SharedMemoryLimitKernels.cu.cs(", exception.Message);
        }

        Run(forceManaged, () => Launch(withBarrier, output, 32, sharedMemBytes: 128));
        Assert.Equal(Enumerable.Range(0, 32).Select(i => withBarrier ? (i + 1) % 32 + 1 : 2 * i), output);
    }

    // The blocks place regions of different sizes; on the managed path they share one array in turn
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DynamicDeclaration_CountPerBlock_EachBlockStartsWithoutRegions(bool forceManaged)
    {
        const int Threads = 8;
        const int Blocks = 4;
        var output = new int[Blocks * Threads];

        Run(forceManaged, () => SharedMemoryLimitKernels.LaunchPerBlockCountKernel(output, Threads, gridDimX: Blocks, blockDimX: Threads, sharedMemBytes: 128));

        Assert.Equal(Enumerable.Range(0, Blocks * Threads).Select(static g => g % Threads + g / Threads + 2 * ((g % Threads + 1) % Threads)), output);
    }

    // 5 ints end at 20; the doubles start at 32 (16-byte alignment) and end at 56
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoDynamicRegions_ExactSize_ExecutesSuccessfully(bool forceManaged)
    {
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryLimitKernels.LaunchTwoRegionsKernel(output, 5, 3, blockDimX: 8, sharedMemBytes: 56));

        Assert.Equal([1 + 1, 2 + 3, 3 + 5, 4, 5, 0, 0, 0], output);
    }

    // 70 static declarations are more than the old 64 of the native path (which ended the process), and are not counted
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ManyStaticDeclarations_AboveLimit_NotCountedAndNotLimited(bool forceManaged)
    {
        const int Threads = 32;
        var output = new int[Threads];

        Run(forceManaged, () => SharedMemoryLimitKernels.LaunchManyStaticDeclarationsKernel(output, Threads, blockDimX: Threads,
            sharedMemBytes: Threads * sizeof(int)));

        // The test checks that the declarations are accepted and not counted, so only threads 0 to 3 touch the static
        // buffers: each reads back its own element of every buffer k, which holds k (0 + 1 + ... + 69). The others
        // read the dynamic buffer only
        Assert.Equal(Enumerable.Range(0, Threads).Select(static t => t < 4 ? t + 69 * 70 / 2 : t), output);
    }

    // Two blocks with counts 4 and 8, kept across a barrier (managed: the redeclaration at a resume finds the region only)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void CountKeptAcrossBarrier_Execution_ExecutesSuccessfully(bool forceManaged)
    {
        var output = new int[16];

        Run(forceManaged, () => SharedMemoryLimitKernels.LaunchHoistedCountKernel(output, gridDimX: 2, blockDimX: 8,
            sharedMemBytes: 8 * sizeof(int)));

        int[] expected = [2, 3, 4, 1, 0, 0, 0, 0, 2, 3, 4, 5, 6, 7, 8, 1];
        Assert.Equal(expected, output);
    }

    // The device function's region is placed before the kernel's, as the kernel reaches them: 56 bytes run, 55 throw on
    // the CPU paths (the reverse order would need only 52). A path that declared the kernel's region at the start of the
    // kernel would pass with 55
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, 56u)]
    [InlineData(true, 56u)]
    [InlineData(false, 55u)]
    [InlineData(true, 55u)]
    public void RegionAfterDeviceFunctionRegion_ExecutionOrder_PlacedInOrderReached(
        bool forceManaged,
        uint sharedMemBytes)
    {
        var output = new int[8];
        void Launch() => SharedMemoryLimitKernels.LaunchRegionOrderKernel(output, 5, 3, blockDimX: 8,
            sharedMemBytes: sharedMemBytes);

        if (sharedMemBytes == 56)
        {
            Run(forceManaged, Launch);
            Assert.Equal([1 + 1, 2 + 3, 3 + 5, 4, 5, 0, 0, 0], output);
            return;
        }

        SkipUndefinedOnCuda();
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => Run(forceManaged, Launch));
        Assert.Contains(LimitMessage, exception.Message);
    }

    private void Launch(bool withBarrier, int[] output, int count, uint sharedMemBytes, uint blockDimX = 32)
    {
        if (withBarrier)
        {
            SharedMemoryLimitKernels.LaunchFillKernel(output, count, blockDimX: blockDimX, sharedMemBytes: sharedMemBytes);
        }
        else
        {
            SharedMemoryLimitKernels.LaunchFillWithoutBarrierKernel(output, count, blockDimX: blockDimX,
                sharedMemBytes: sharedMemBytes);
        }
    }

    // The managed path exists only on the CPU dialects
    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }

    private void SkipUndefinedOnCuda() =>
        Skip.If(IsCudaDialect, "CUDA traps on these launches; only the CPU paths turn them into exceptions.");
}
