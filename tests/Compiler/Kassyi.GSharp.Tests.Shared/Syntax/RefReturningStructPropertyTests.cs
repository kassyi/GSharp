#nullable enable
using System;
using System.Linq;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// A ref-returning property of a struct reads and writes the location it returns, on the managed and the native path of
/// the project.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class RefReturningStructPropertyTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RefProperty_CompoundAssignmentAndStep_WritesTheReturnedLocation(bool managed)
    {
        int[] data = [1, 2, 3, 4];
        var output = new int[4];

        Run(managed, () => RefReturningStructPropertyKernels.LaunchRefPropertyKernel(data, output, blockDimX: 4));

        // Current: ((d + 1) * 3) + 1, then + 100 through a ref local and + 1000 through a ref argument; the output is
        // Current + CurrentReadOnly
        Assert.Equal([1107, 1110, 1113, 1116], data);
        Assert.Equal([2214, 2220, 2226, 2232], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_GetterWithSideEffect_RunsOncePerCompoundAssignment(bool managed)
    {
        int[] data = [.. Enumerable.Range(1, 8)];
        var output = new int[2];

        Run(
            managed,
            () => RefReturningStructPropertyKernels.LaunchRefPropertySideEffectKernel(data, output, blockDimX: 2));

        // Each thread owns four elements: the first +1, the second ++, the third *3, the fourth untouched; the index
        // moved once per statement.
        Assert.Equal([2, 3, 9, 4, 6, 7, 21, 8], data);
        Assert.Equal([3, 7], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefFunction_ArgumentWithSideEffect_RunsOncePerCompoundAssignment(bool managed)
    {
        int[] data = [.. Enumerable.Range(1, 8)];
        var output = new int[2];

        Run(
            managed,
            () => RefReturningStructPropertyKernels.LaunchRefFunctionSideEffectKernel(data, output, blockDimX: 2));

        Assert.Equal([2, 3, 9, 4, 6, 7, 21, 8], data);
        Assert.Equal([3, 7], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefReadOnlyPointer_PropertyFunctionAndLocalFunction_ReadsThePointer(bool managed)
    {
        var output = new int[2];

        Run(managed, () => RefReturningStructPropertyKernels.LaunchRefReadOnlyPointerKernel(output, blockDimX: 1));

        // 9 through the property and again through the function; 9 through a local function
        Assert.Equal([18, 9], output);
    }
}
