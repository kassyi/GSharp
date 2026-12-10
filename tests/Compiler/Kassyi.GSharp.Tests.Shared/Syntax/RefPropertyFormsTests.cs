#nullable enable
using System;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// A write through a ref-returning struct property runs the getter once, in the C# order, for a simple assignment, a
/// step used as a value and a compound assignment of every element type, on the managed and the native path of the
/// project.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class RefPropertyFormsTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_SimpleAssignment_RunsTheGetterBeforeTheValue(bool managed)
    {
        var data = new int[8];
        var output = new int[2];

        Run(managed, () => RefPropertyFormsKernels.LaunchSimpleAssignmentKernel(data, output, blockDimX: 2));

        // The getter moves Index to base + 1 before the value reads it
        Assert.Equal([1, 0, 0, 0, 5, 0, 0, 0], data);
        Assert.Equal([1, 5], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_StepUsedAsValue_RunsTheGetterOncePerStep(bool managed)
    {
        int[] data = [1, 2, 3, 4, 5, 6, 7, 8];
        var postfix = new int[2];
        var prefix = new int[2];
        var index = new int[2];

        Run(managed, () => RefPropertyFormsKernels.LaunchStepAsValueKernel(data, postfix, prefix, index, blockDimX: 2));

        Assert.Equal([2, 3, 3, 4, 6, 7, 7, 8], data);
        Assert.Equal([1, 5], postfix);
        Assert.Equal([3, 7], prefix);
        Assert.Equal([2, 6], index);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_FloatAndBoolCompoundAssignment_RunsTheGetterOnce(bool managed)
    {
        float[] floats = [1, 2, 3, 4, 5, 6, 7, 8];
        bool[] flags = [true, true, true, true, true, true, true, true];
        var index = new int[2];

        Run(managed, () => RefPropertyFormsKernels.LaunchFloatAndBoolKernel(floats, flags, index, blockDimX: 2));

        Assert.Equal([2.5f, 4f, 3f, 4f, 6.5f, 12f, 7f, 8f], floats);
        Assert.Equal([true, true, false, false, true, true, false, false], flags);
        Assert.Equal([4, 8], index);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_ValueChangesTheField_WritesTheLocationFoundFirst(bool managed)
    {
        int[] data = [10, 20, 30, 40];
        float[] floats = [1, 2, 3, 4];
        var output = new int[1];

        Run(
            managed,
            () => RefPropertyFormsKernels.LaunchValueChangesTheLocationKernel(data, floats, output, blockDimX: 1));

        // C# finds the location (element 0) before it evaluates the value, which moves Index to 2
        Assert.Equal([12, 20, 30, 40], data);
        Assert.Equal([3f, 2f, 3f, 4f], floats);
        Assert.Equal([2], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_ValueChangesTheArray_WritesTheLocationFoundFirst(bool managed)
    {
        var data = new int[4];
        var output = new int[1];

        Run(managed, () => RefPropertyFormsKernels.LaunchValueChangesTheArrayKernel(data, output, blockDimX: 1));

        // The location is element 0 (found before the value writes it); a second call of the getter would find
        // element 2
        Assert.Equal([2, 0, 0, 0], data);
        Assert.Equal([2], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_FloatValueChangesTheArray_WritesTheLocationFoundFirst(bool managed)
    {
        var floats = new float[4];
        var output = new int[1];

        Run(managed, () => RefPropertyFormsKernels.LaunchFloatValueChangesTheArrayKernel(floats, output, blockDimX: 1));

        Assert.Equal([2f, 0f, 0f, 0f], floats);
        Assert.Equal([2], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_ReadonlyReceiverAndReadonlyRefs_WriteTheSharedArray(bool managed)
    {
        int[] data = [5, 0];
        var output = new int[2];

        Run(managed, () => RefPropertyFormsKernels.LaunchReceiverFormsKernel(data, output, blockDimX: 1));

        // in parameter: the copy shares Data, so +1 reaches the array (6); then 6 + 6 * 2 = 18; First += 10 gives 16
        Assert.Equal([18, 16], output);
        Assert.Equal([16, 0], data);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_NamedWithoutReceiver_RunsTheGetterOncePerStatement(bool managed)
    {
        var data = new int[8];
        var output = new int[2];

        Run(managed, () => RefPropertyFormsKernels.LaunchImplicitThisKernel(data, output, blockDimX: 2));

        // Next += 1 and Next++ each run the getter once: Index moves by 2 and two elements change by 1
        Assert.Equal([1, 1, 0, 0, 1, 1, 0, 0], data);
        Assert.Equal([2, 6], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_ReturnsAReferenceToItsOwnField_WritesTheField(bool managed)
    {
        var output = new int[2];

        Run(managed, () => RefPropertyFormsKernels.LaunchOwnFieldKernel(output, blockDimX: 2));

        Assert.Equal([6, 6], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_ReadOperandBeforeAWrite_KeepsTheValueItRead(bool managed)
    {
        int[] data = [10, 0, 0, 0];
        var output = new int[1];

        Run(managed, () => RefPropertyFormsKernels.LaunchReadOperandKernel(data, output, blockDimX: 1));

        // C# reads the left operand (10) before the right operand writes 5
        Assert.Equal([15], output);
        Assert.Equal([5, 0, 0, 0], data);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void Property_ComputedReadOperandBeforeAWrite_KeepsTheValueItRead(bool managed)
    {
        int[] data = [10, 0, 0, 0];
        var output = new int[1];

        Run(managed, () => RefPropertyFormsKernels.LaunchComputedOperandKernel(data, output, blockDimX: 1));

        Assert.Equal([15], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_InReceiverWithSideEffectGetter_ChangesOnlyTheCopy(bool managed)
    {
        int[] data = [5, 0];
        var output = new int[1];

        Run(managed, () => RefPropertyFormsKernels.LaunchInReceiverSideEffectKernel(data, output, blockDimX: 1));

        // The getter runs on a copy of the in parameter: the caller's Index stays 0 and element 0 gets +1
        Assert.Equal([6, 0], data);
        Assert.Equal([0], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_FirstTargetOfADeconstruction_RunsTheGetterBeforeTheValues(bool managed)
    {
        var data = new int[4];
        var output = new int[2];

        Run(
            managed,
            () => RefPropertyReceiverKernels.LaunchDeconstructionFirstTargetKernel(data, output, blockDimX: 1));

        // C# names the location (element 0, Index becomes 1) before it evaluates (holder.Index, 5)
        Assert.Equal([1, 0, 0, 0], data);
        Assert.Equal([1, 5], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_SecondTargetOfADeconstruction_RunsTheGetterBeforeTheValues(bool managed)
    {
        var data = new int[4];
        var output = new int[2];

        Run(
            managed,
            () => RefPropertyReceiverKernels.LaunchDeconstructionSecondTargetKernel(data, output, blockDimX: 1));

        Assert.Equal([7, 0, 0, 0], data);
        Assert.Equal([1, 1], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_DeconstructionValuesReadTheIndex_SeeTheGetterStep(bool managed)
    {
        var data = new int[4];
        var output = new int[2];

        Run(managed, () => RefPropertyReceiverKernels.LaunchDeconstructionBothReadsKernel(data, output, blockDimX: 1));

        Assert.Equal([11, 0, 0, 0], data);
        Assert.Equal([1, 1], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_UnscopedRefGetterOnInReceiver_KeepsEachCopyForTheMethod(bool managed)
    {
        var output = new int[3];

        Run(managed, () => RefPropertyReceiverKernels.LaunchInReceiverReferenceKernel(output, blockDimX: 1));

        // Each access of c.P / c.Q is a copy of the in parameter: 6, then 1 + 7 and 2 + 100 in two other copies;
        // the caller's fields do not change
        Assert.Equal([6008102, 1, 2], output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void RefProperty_UnscopedRefStepOnInReceiver_ChangesOnlyTheCopy(bool managed)
    {
        var output = new int[2];

        Run(managed, () => RefPropertyReceiverKernels.LaunchInReceiverStepKernel(output, blockDimX: 1));

        Assert.Equal([1, 1], output);
    }
}
