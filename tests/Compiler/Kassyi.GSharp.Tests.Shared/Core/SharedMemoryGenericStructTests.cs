#nullable enable
using System;
using System.Linq;
using Kassyi.GSharp.Runtime;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryGenericStructKernels"/> on CUDA and on both CPU paths (#543): a
/// <c>SharedMemory&lt;T&gt;</c> declared in a member of a generic struct is one buffer per closed struct type, the same
/// on the GPU and on the CPU paths.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryGenericStructTests : TranspilerTestBase
{
    private static int[] Lanes(int first) => Enumerable.Range(first, 32).ToArray();

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructGetter_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchGetterKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructSetter_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchSetterKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructStaticMethod_TwoClosedTypes_ShareOneBuffer(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchStaticMethodKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(200), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedTypeOfGenericStruct_TwoClosedOuters_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchNestedTypeKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructGetter_SameClosedTypeTwoValues_ShareMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchSameClosedTypeKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(200), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructUse_InsideAnotherUseOfTheSameClosedType_ReadsTheWrittenValue(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchNestedUseSameClosedTypeKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructUse_InsideAUseOfAnotherClosedType_ReadsFromItsOwnType(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchNestedUseOtherClosedTypeKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(200), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericStructGetter_InBarrierFreeDeviceFunction_ReadsTheKernelsBuffer(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged,
            () => SharedMemoryGenericStructKernels.LaunchDeviceFunctionUseKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NonGenericStructGetter_Execution_KeepsOneBuffer(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericStructKernels.LaunchNonGenericKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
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
