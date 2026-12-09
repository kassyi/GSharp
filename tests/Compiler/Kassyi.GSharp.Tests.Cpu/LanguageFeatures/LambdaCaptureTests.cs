#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Cpu.LanguageFeatures;

/// <summary>
/// A lambda kept after the scope of a variable it captures reads the value C# keeps for it: each iteration of a loop
/// has its own variable, and a variable that nothing writes after the lambda is made is copied into the C++ closure.
/// The expected values come from the same C# run on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class LambdaCaptureTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableCapture_LambdaKeptPastIteration_ReadsItsOwnIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.ForeachVariableKeptPastIteration);

        Run(managed,
            () => LambdaCaptureKernels.LaunchForeachVariableKeptPastIterationKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: the second iteration: e = 1, so 1 * 100 + 20
        Assert.Equal(120, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LoopBodyLocalCapture_LambdaKeptPastIteration_ReadsItsOwnIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.LoopBodyLocalKeptPastIteration);

        Run(managed,
            () => LambdaCaptureKernels.LaunchLoopBodyLocalKeptPastIterationKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: the second iteration: 10 + 0 + 1
        Assert.Equal(11, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void BlockLocalCapture_LambdaKeptPastBlock_ReadsTheValueAtCapture(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.BlockLocalKeptPastBlock);

        Run(managed, () => LambdaCaptureKernels.LaunchBlockLocalKeptPastBlockKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: 3 * 0 + 1
        Assert.Equal(1, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalFunctionCapture_ConvertedAndKeptPastIteration_ReadsItsOwnIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.LocalFunctionConvertedKeptPastIteration);

        Run(managed,
            () => LambdaCaptureKernels.LaunchLocalFunctionConvertedKeptPastIterationKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: the second iteration: 10 + 0 + 1
        Assert.Equal(11, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachStructVariableCapture_ReadonlyMemberCall_ReadsItsOwnIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.ForeachStructVariableReadonlyCall);

        Run(managed,
            () => LambdaCaptureKernels.LaunchForeachStructVariableReadonlyCallKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: the box with X = 1, twice
        Assert.Equal(2, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TwoCapturedLocals_LambdaKeptPastIteration_ReadsBothOfItsIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.TwoCapturedLocalsKeptPastIteration);

        Run(managed,
            () => LambdaCaptureKernels.LaunchTwoCapturedLocalsKeptPastIterationKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: a = 1, b = 10
        Assert.Equal(11, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void DelegateCapturingDelegate_KeptPastIteration_ReadsItsOwnIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.DelegateCapturingDelegateKeptPastIteration);

        Run(managed,
            () => LambdaCaptureKernels.LaunchDelegateCapturingDelegateKeptPastIterationKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: j = 20, plus 1
        Assert.Equal(21, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NestedLambdaCapture_OuterKeptPastIteration_ReadsItsOwnIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.NestedLambdaKeptPastIteration);

        Run(managed,
            () => LambdaCaptureKernels.LaunchNestedLambdaKeptPastIterationKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: j = 20
        Assert.Equal(20, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AccumulatorCapture_FrozenBeforeLambda_ReadsTheFinalValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.AccumulatorFrozenBeforeLambda);

        Run(managed,
            () => LambdaCaptureKernels.LaunchAccumulatorFrozenBeforeLambdaKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: 0 + 2 + 3
        Assert.Equal(5, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IfElseAssignedLocalCapture_FrozenBeforeLambda_ReadsTheAssignedValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.IfElseAssignedBeforeLambda);

        Run(managed, () => LambdaCaptureKernels.LaunchIfElseAssignedBeforeLambdaKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: thread 0 is even
        Assert.Equal(1, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void WhileConditionOutVariableCapture_LambdaKeptPastIteration_ReadsItsOwnIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.WhileConditionOutVariableKeptPastIteration);

        Run(managed,
            () => LambdaCaptureKernels.LaunchWhileConditionOutVariableKeptPastIterationKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: 10 + 20 * 100
        Assert.Equal(2010, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ForConditionOutVariableCapture_LambdaKeptPastIteration_ReadsItsOwnIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.ForConditionOutVariableKeptPastIteration);

        Run(managed,
            () => LambdaCaptureKernels.LaunchForConditionOutVariableKeptPastIterationKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: 1 * 1000 + 11
        Assert.Equal(1011, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalFunctionCalledFromKeptLambda_NoCapture_ReadsItsResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.LocalFunctionCalledFromKeptLambdaNoCapture);

        Run(managed,
            () => LambdaCaptureKernels.LaunchLocalFunctionCalledFromKeptLambdaNoCaptureKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: 7 + 0
        Assert.Equal(7, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaKeptInItsIteration_WrittenAfterCreation_SeesTheWrite(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.LambdaInLoopHolderInsideScope);

        Run(managed,
            () => LambdaCaptureKernels.LaunchLambdaInLoopHolderInsideScopeKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: (10 + 1) + (11 + 1) + (12 + 1)
        Assert.Equal(36, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IfConditionOutVariableCapture_WrittenAfterIf_SeesTheWrite(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.IfConditionOutVariableWrittenAfterIf);

        Run(managed,
            () => LambdaCaptureKernels.LaunchIfConditionOutVariableWrittenAfterIfKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: 7 + 1 + t
        Assert.Equal(8, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void BlockReenteredByGotoCapture_LambdaKeptPastBlock_ReadsTheFirstVariable(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.BlockReenteredByGoto);

        Run(managed, () => LambdaCaptureKernels.LaunchBlockReenteredByGotoKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // The second pass makes a new variable with t + 1; the lambda made in the first pass keeps t
        Assert.Equal(0, output[0]);
        Assert.Equal(5, output[5]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CapturedHolderOfLambda_ShownByAnotherLambda_ReadsTheLastIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.CapturedHolderOfLambda);

        Run(managed, () => LambdaCaptureKernels.LaunchCapturedHolderOfLambdaKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // The last iteration: e = 1, j = 2
        Assert.Equal(2, output[0]);
    }

    // The variable and the holder both live as long as the member, so the write after the lambda is made is the value
    // that C# reads (a copy would read t). The forms report nothing, so they must run as C# does; CUDA cannot keep the
    // reassigned delegate (#2251)
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CapturedHolderAtMethodScope_VariableWrittenAfterLambda_SeesTheWrite(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.HolderCapturedAtMethodScope);

        Run(managed,
            () => LambdaCaptureKernels.LaunchHolderCapturedAtMethodScopeKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // A copy made when the lambda is made would read t
        Assert.Equal(5, output[0]);
        Assert.Equal(5, output[7]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceTakenHolderAtMethodScope_VariableWrittenAfterLambda_SeesTheWrite(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.HolderReferenceTakenAtMethodScope);

        Run(managed,
            () => LambdaCaptureKernels.LaunchHolderReferenceTakenAtMethodScopeKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(5, output[0]);
        Assert.Equal(5, output[7]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StackArrayCapture_LambdaPassedAsArgument_ReadsTheArray(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureKernels.StackArrayLambdaPassedAsArgument);

        Run(managed,
            () => LambdaCaptureKernels.LaunchStackArrayLambdaPassedAsArgumentKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(7, output[7]);
    }

#if GSHARP_BOTH_STACKS
    // Built with both barrier models set to Stack, which makes the delegate and the captured variable real locals
    // across the barrier (just test-native-stack, just test-managed-stack)
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableCapture_BarrierInLoop_ReadsItsOwnIteration(bool managed)
    {
        int[] src = [1, 2, 3];
        var output = new int[ThreadCount];

        Run(managed,
            () => LambdaCaptureKernels.LaunchForeachVariableBarrierInLoopKernel(src, output, blockDimX: ThreadCount));

        Assert.Equal(HostValues(static t => 200 + t), output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LoopBodyLocalCapture_BarrierInLoop_ReadsItsOwnIteration(bool managed)
    {
        var output = new int[ThreadCount];

        Run(managed, () => LambdaCaptureKernels.LaunchLoopBodyLocalBarrierInLoopKernel(output, blockDimX: ThreadCount));

        Assert.Equal(HostValues(static t => 11 + t), output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void BlockLocalCapture_BarrierAfterBlock_ReadsTheValueAtCapture(bool managed)
    {
        var output = new int[ThreadCount];

        Run(managed,
            () => LambdaCaptureKernels.LaunchBlockLocalBarrierAfterBlockKernel(output, blockDimX: ThreadCount));

        Assert.Equal(HostValues(static t => 3 * t + 1), output);
    }

#endif
    private static int[] HostValues(Func<int, int> function)
    {
        var values = new int[ThreadCount];
        for (int t = 0; t < values.Length; t++)
        {
            values[t] = function(t);
        }

        return values;
    }
}
