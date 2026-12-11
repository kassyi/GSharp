using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="OperatorMacroArgumentKernels"/> on the native target (CPU or CUDA), whose values the
/// managed fallback must reproduce (<c>OperatorMacroArgumentManagedTests</c>).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class OperatorMacroArgumentTests : TranspilerTestBase
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Expand_InOperand_IsPassed()
    {
        var result = new int[1];

        OperatorMacroArgumentKernels.LaunchInArgumentKernel(result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.InArgument, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_InOperandBeforeInnerWrite_IsReadThroughItsVariable()
    {
        InValue[] values = [new InValue(3), new InValue(5)];
        var result = new int[2];

        OperatorMacroArgumentKernels.LaunchInSpillKernel(values, result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.InSpill, new[] { result[0], result[1], values[0].V, values[1].V });
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_RefResultBeforeInnerCall_IsElementChosenFirst()
    {
        var values = new SpillValue[2];
        var calls = new int[1];

        OperatorMacroArgumentKernels.LaunchRefSpillKernel(values, calls, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.RefSpill, new[] { values[0].V, values[1].V, calls[0] });
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Expand_OutResult_IsAssignedByTarget()
    {
        var result = new int[2];

        OperatorMacroArgumentKernels.LaunchOutResultKernel(result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.OutResult, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_InOperandReturnedByReferenceBeforeInnerWrite_IsReadThroughReference()
    {
        InValue[] values = [new InValue(3), new InValue(5)];
        var result = new int[2];

        OperatorMacroArgumentKernels.LaunchRefCallSpillKernel(values, result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.InSpill, new[] { result[0], result[1], values[0].V, values[1].V });
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_SharedMemoryInOperandBeforeInnerWrite_IsReadThroughElement()
    {
        var result = new int[3];

        OperatorMacroArgumentKernels.LaunchSharedRefSpillKernel(result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.SharedSpill, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Expand_AutoPropertyTargetAndOperand_UsesStorage()
    {
        var result = new int[5];

        OperatorMacroArgumentKernels.LaunchPropertyTargetKernel(result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.PropertyTarget, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_InlineArrayTemporaryElementWithCheckedOperand_ReadsTheElement()
    {
        int[] xs = [3, 4];
        int[] ys = [5, 6];
        var result = new int[2];

        OperatorMacroArgumentKernels.LaunchInlineArrayTemporarySpillKernel(xs, ys, result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.InlineArrayTemporarySpill, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_AutoPropertyOfCheckedElement_UsesStorage()
    {
        var holders = new PropHolder[2];
        AliasValue[] values = [new AliasValue(2), new AliasValue(5)];
        var result = new int[2];

        OperatorMacroArgumentKernels.LaunchPropertyArraySpillKernel(holders, values, result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.PropertyArraySpill, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_PointerElementThroughTemporaryInlineArray_ReadsTheElement()
    {
        AliasValue[] values = [new AliasValue(1), new AliasValue(10)];
        var result = new int[1];

        OperatorMacroArgumentKernels.LaunchPointerInTemporaryInlineArraySpillKernel(values, 0, result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.PointerInTemporaryInlineArraySpill, result);
    }
}

/// <summary>The expected values of <see cref="OperatorMacroArgumentKernels"/>.</summary>
internal static class OperatorMacroArgumentCases
{
    // 1 * 10 + 2
    public static readonly int[] InArgument = [12];

    // a & b = 12 writes values[0] = 7 first; the outer target reads values[0] through its in parameter: 7 * 10 + 12
    // (42 if the element were copied before the inner call); two calls; values[1] untouched
    public static readonly int[] InSpill = [82, 2, 7, 5];

    // values[0] = 1 * 10 + (2 * 10 + 3), values[1] untouched, two calls
    public static readonly int[] RefSpill = [33, 0, 2];

    // 4 + 4, 5 + 5
    public static readonly int[] OutResult = [8, 10];

    // a | b = 12 writes shared[0] = 7 first; the outer target reads shared[0] through its in parameter: 7 * 10 + 12 (42
    // if the element were copied before the inner call); shared[0] written again, shared[1] untouched
    public static readonly int[] SharedSpill = [82, 7, 5];

    // h.P = x + y: 1 + 10 = 11, then 11 + 1 * 100. h.P = h.P + y: 111 + 10 = 121, then left is the result itself:
    // 121 + 121 * 100 (11221 if left were a copy). o.Holder.P = x + y as the first; h.P = o.Auto.P + y reads a copy
    // of o.Holder: 121 + 111 * 100. The device function: as the first
    public static readonly int[] PropertyTarget = [111, 12221, 111, 11221, 111];

    // Identity(buffer)[i] * 10 + ys[i]: 3 * 10 + 5, 4 * 10 + 6
    public static readonly int[] InlineArrayTemporarySpill = [35, 46];

    // holders[0].P = 2 + 5, then 7 + 2 * 100 (0 if the result were a copy). holders[1].P = 1 + 2, then left is the
    // result itself: 3 + 3 * 100 (103 if left were a copy)
    public static readonly int[] PropertyArraySpill = [207, 303];

    // values[0] = 1 + 10, then left is values[0] itself: 11 + 11 * 100 (111 if left were a copy)
    public static readonly int[] PointerInTemporaryInlineArraySpill = [1111];
}
