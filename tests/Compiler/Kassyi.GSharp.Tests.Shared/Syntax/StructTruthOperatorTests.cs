namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// C# tests a struct in a condition (<c>if</c>, <c>while</c>, <c>do</c>, <c>for</c>, <c>?:</c>) with its
/// <c>operator true</c>, a call that has no syntax of its own; the kernel calls the operator's device function there
/// (<see cref="StructTruthOperatorKernels"/>).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class StructTruthOperatorTests
{
    private const int Count = 4;

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void TruthIfKernel_StructCondition_CallsOperatorTrue()
    {
        var output = new int[Count];

        StructTruthOperatorKernels.LaunchTruthyStructOnlyKernel(new int[Count], blockDimX: Count);
        StructTruthOperatorKernels.LaunchTruthIfKernel(output, blockDimX: Count);

        Assert.Equal([0, 1, 1, 1], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void TruthTernaryKernel_StructCondition_CallsOperatorTrue()
    {
        var output = new int[Count];

        StructTruthOperatorKernels.LaunchTruthTernaryKernel(output, blockDimX: Count);

        Assert.Equal([200, 100, 100, 200], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TruthParenthesizedKernel_ParenthesizedCondition_CallsOperatorTrueOnce()
    {
        var output = new int[Count];

        StructTruthOperatorKernels.LaunchTruthParenthesizedKernel(output, blockDimX: Count);

        Assert.Equal([0, 1, 1, 1], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void TruthWhileKernel_StructCondition_StopsWhenOperatorTrueFails()
    {
        var output = new int[Count];

        StructTruthOperatorKernels.LaunchTruthWhileKernel(output, blockDimX: Count);

        Assert.Equal([0, 1, 2, 3], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void TruthDoAndForKernel_StructConditions_CallOperatorTrue()
    {
        var output = new int[2 * Count];

        StructTruthOperatorKernels.LaunchTruthDoAndForKernel(output, blockDimX: Count);

        // do: at least once, so max(t, 1); for: t
        Assert.Equal([1, 0, 1, 1, 2, 2, 3, 3], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TruthSignedKernel_NeitherTrueNorFalse_TakesTheElseBranch()
    {
        var output = new int[3];

        StructTruthOperatorKernels.LaunchTruthSignedKernel(output, blockDimX: 3);

        // operator true is not the negation of operator false: 0 is neither
        Assert.Equal([0, 0, 1], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TruthGetterKernel_GettersTestingAStruct_CallOperatorTrue()
    {
        var output = new int[2 * Count];

        StructTruthOperatorKernels.LaunchTruthGetterKernel(output, blockDimX: Count);

        // Sign of Truthy { V = t }, then Pick of a holder of it
        Assert.Equal([0, 9, 1, 7, 1, 7, 1, 7], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TruthMacroResultKernel_ConditionalAndResult_IsTestedWithOperatorTrue()
    {
        // (a, b): false(-1) keeps a = -1; 0 * 10 + 5 = 5; 1 * 10 - 20 = -10; 0 * 10 + 0 = 0
        int[] input = [-1, 5, 0, 5, 1, -20, 0, 0];
        var output = new int[Count];

        StructTruthOperatorKernels.LaunchTruthMacroResultKernel(input, output, blockDimX: Count);

        Assert.Equal([2, 1, 2, 2], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TruthMacroOwnGetterKernel_GetterOfAStructWithOperatorMacros_CallsOperatorFalse()
    {
        var output = new int[3];

        StructTruthOperatorKernels.LaunchTruthMacroOwnGetterKernel(output, blockDimX: 3);

        // V = -1: false(-1) keeps it; V = 0: 0 * 10 + 2; V = 1: 1 * 10 + 2
        Assert.Equal([-1, 2, 12], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TruthConversionWinsKernel_ConversionToBoolAndOperatorTrue_UsesTheConversion()
    {
        var output = new int[3];

        StructTruthOperatorKernels.LaunchTruthConversionWinsKernel(output, blockDimX: 3);

        // The conversion is V == 1; operator true would give [0, 0, 1]
        Assert.Equal([0, 1, 0], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void TruthLiftedKernel_OperatorOverTheNullableStruct_ConvertsTheOperand()
    {
        var output = new int[Count];

        StructTruthOperatorKernels.LaunchTruthLiftedKernel(output, blockDimX: Count);

        Assert.Equal([0, 0, 1, 1], output);
    }
}
