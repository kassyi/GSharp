#nullable enable
using System;
using System.Collections.Immutable;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// An array of structs that hold arrays is marshaled element by element, and a ref struct of plain values launches,
/// on the managed and the native path of the project.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class ParameterValueTests : SpanKernelPathTestBase
{
    private static ArrayHolderElement[] Holders() =>
    [
        new() { Values = [0, 11], Offset = 100 },
        new() { Values = [0, 22], Offset = 200 },
        new() { Values = [0, 33], Offset = 300 },
    ];

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayOfHolders_ElementsHoldArrays_ReadsEachHeldArray(bool managed)
    {
        var holders = Holders();
        var output = new int[3];

        Run(managed, () => ParameterValueKernels.LaunchArrayOfHoldersKernel(holders, output, blockDimX: 3));

        Assert.Equal([111, 222, 333], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SpanOfHolders_ElementsHoldArrays_ReadsEachHeldArray(bool managed)
    {
        var holders = Holders();
        var output = new int[3];

        Run(managed, () => ParameterValueKernels.LaunchSpanOfHoldersKernel(holders.AsSpan(), output, blockDimX: 3));

        Assert.Equal([111, 222, 333], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImmutableArrayOfHolders_ElementsHoldArrays_ReadsEachHeldArray(bool managed)
    {
        var holders = ImmutableArray.Create(Holders());
        var output = new int[3];

        Run(managed, () => ParameterValueKernels.LaunchImmutableArrayOfHoldersKernel(holders, output, blockDimX: 3));

        Assert.Equal([111, 222, 333], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void ValueOnlyRefStruct_AsKernelParameter_ReadsItsFields(bool managed)
    {
        var output = new int[3];

        Run(managed, () => ParameterValueKernels.LaunchValueOnlyRefStructKernel(
            new ValueOnlyRefStruct { Count = 7, Scale = 3 }, output, blockDimX: 3));

        Assert.Equal([21, 22, 23], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void ArrayOfHolders_WritesThroughTheElement_ReachesTheHostArrays(bool managed)
    {
        var holders = Holders();
        var output = new int[3];

        Run(managed, () => ParameterValueKernels.LaunchWriteHeldArrayKernel(holders, output, blockDimX: 3));

        // The held array is shared with the host; the Offset of an element struct is written to the element
        Assert.Equal([7, 8, 9], holders.Select(static h => h.Values[0]).ToArray());
        Assert.Equal([9, 10, 11], output);
        Assert.Equal([9, 10, 11], holders.Select(static h => h.Offset).ToArray());
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void FixedBufferRefStruct_AsKernelParameter_CopiesTheBuffer(bool managed)
    {
        var output = new int[1];

        Run(managed, () => ParameterValueKernels.LaunchFixedBufferRefStructKernel(MakeFixedBuffer(), output, blockDimX: 1));

        Assert.Equal([15], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NestedFixedBufferRefStruct_AsKernelParameter_CopiesTheBuffer(bool managed)
    {
        var output = new int[1];

        Run(
            managed,
            () => ParameterValueKernels.LaunchNestedFixedBufferRefStructKernel(MakeNestedFixedBuffer(), output, blockDimX: 1));

        Assert.Equal([15], output);
    }

    // A ref struct cannot be captured by the lambda that Run takes, so the lambda builds it
    private static unsafe FixedBufferRefStruct MakeFixedBuffer()
    {
        var holder = new FixedBufferRefStruct { Count = 10 };
        holder.Values[0] = 1;
        holder.Values[3] = 4;
        return holder;
    }

    private static unsafe NestedFixedBufferRefStruct MakeNestedFixedBuffer()
    {
        var holder = new NestedFixedBufferRefStruct { Count = 10 };
        holder.Inner.Values[1] = 2;
        holder.Inner.Values[2] = 3;
        return holder;
    }
}
