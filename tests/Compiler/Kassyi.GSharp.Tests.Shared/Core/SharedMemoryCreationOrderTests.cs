#nullable enable
using System;
using Kassyi.GSharp.Runtime;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryCreationOrderKernels"/> on CUDA and on both CPU paths (#2295): a creation beside an
/// argument that may throw builds, and each thread reads back what it stored.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryCreationOrderTests : TranspilerTestBase
{
    private static readonly int[] s_divisors = [1, 2, 4, 5, 10, 20, 25, 50];
    private static readonly int[] s_quotients = [100, 50, 25, 20, 10, 5, 4, 2];

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void CreationBesideThrowingArgument_EveryDivisorNonZero_StoresTheQuotient(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged,
            () => SharedMemoryCreationOrderKernels.LaunchCreationBesideThrowingArgumentKernel(
                output, (int[])s_divisors.Clone(), blockDimX: 8));

        Assert.Equal(s_quotients, output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void CreationAfterThrowingArgument_EveryDivisorNonZero_StoresTheQuotient(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged,
            () => SharedMemoryCreationOrderKernels.LaunchCreationAfterThrowingArgumentKernel(
                output, (int[])s_divisors.Clone(), blockDimX: 8));

        Assert.Equal(s_quotients, output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DynamicCreationBesideThrowingArgument_EveryDivisorNonZero_StoresTheQuotient(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged,
            () => SharedMemoryCreationOrderKernels.LaunchDynamicCreationBesideThrowingArgumentKernel(
                output, (int[])s_divisors.Clone(), 8, blockDimX: 8, sharedMemBytes: 8 * sizeof(int)));

        Assert.Equal(s_quotients, output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReceiverReboundByArgument_ByValueExtension_UsesTheMemoryReadFirst(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[8];

        Run(forceManaged, () => SharedMemoryCreationOrderKernels.LaunchReceiverReboundByArgumentKernel(
            output, blockDimX: 8));

        Assert.Equal([200, 201, 202, 203, 204, 205, 206, 207], output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void CreationBesideThrowingArgument_ZeroDivisor_ThrowsDivideByZero(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        Skip.If(IsCudaDialect, "The CUDA build reports a device-side trap, not the C# exception.");
        var divisors = new[] { 1, 1, 0, 1, 1, 1, 1, 1 };
        var output = new int[8];

        var ex = Record.Exception(() => Run(forceManaged,
            () => SharedMemoryCreationOrderKernels.LaunchCreationBesideThrowingArgumentKernel(
                output, divisors, blockDimX: 8)));

        Assert.IsType<DivideByZeroException>(ex);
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
