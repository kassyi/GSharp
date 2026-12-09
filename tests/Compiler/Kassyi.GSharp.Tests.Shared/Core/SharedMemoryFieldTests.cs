#nullable enable
using System;
using Kassyi.GSharp.Runtime;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryFieldKernels"/> on CUDA and on both CPU paths (#2163): a ref struct with a
/// <c>SharedMemory&lt;T&gt;</c> field is built, and its field holds the memory it was given.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryFieldTests : TranspilerTestBase
{
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructField_NoBarrier_ReadsWhatItWrote(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchFieldWriteReadKernel(data, blockDimX: 8));

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructField_AssignedFromLocal_SharesTheMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchFieldFromLocalKernel(data, blockDimX: 8));

        Assert.Equal([5, 6, 7, 8, 9, 10, 11, 12], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructField_PassedByRef_CalleeWritesElement(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchFieldPassedByRefKernel(data, blockDimX: 8));

        Assert.Equal([10, 11, 12, 13, 14, 15, 16, 17], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructField_PassedByIn_CalleeWritesElement(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchFieldPassedByInKernel(data, blockDimX: 8));

        Assert.Equal([20, 21, 22, 23, 24, 25, 26, 27], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void RefStructComputedProperty_ReturnsAndAcceptsTheMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchPropertyWriteReadKernel(data, blockDimX: 8));

        Assert.Equal([50, 51, 52, 53, 54, 55, 56, 57], data);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void LocalFunctionReturningSharedMemoryByRef_AssignsTheCallerLocal(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var data = new int[8];

        Run(forceManaged, () => SharedMemoryFieldKernels.LaunchLocalFunctionRefReturnKernel(data, blockDimX: 8));

        Assert.Equal([90, 91, 92, 93, 94, 95, 96, 97], data);
    }

    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
