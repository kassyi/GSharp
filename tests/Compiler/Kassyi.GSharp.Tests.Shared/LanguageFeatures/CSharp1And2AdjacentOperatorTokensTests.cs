#nullable enable
using System;
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// A unary operator next to an operand that begins with the same sign (<c>- -q</c>, <c>+ ++q</c>), run on the managed path and the native path of the project; the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp1And2AdjacentOperatorTokensTests : SpanKernelPathTestBase
{
    private static int[] Expected(Func<int, int[], int> host)
    {
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = host(t, ah);
        }
        return expected;
    }

    private void RunAndCompare(bool managed, Func<int, int[], int> host, Action<int[], int[]> launch)
    {
        var expected = Expected(host);
        var output = new int[CSharp1And2Input.ThreadCount];
        var a = CSharp1And2Input.Create();

        Run(managed, () => launch(output, a));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NegatedNegation_InKernelBody_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, NegatedNegationKernels.NegatedNegation,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NegatedNegation_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed) =>
        // The host cannot run the barrier: the twin without it has the same body
        RunAndCompare(managed, NegatedNegationKernels.NegatedNegation,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationAfterBarrierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AdjacentOperatorTokens_InKernelBody_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AdjacentOperatorTokensKernels.AdjacentOperatorTokens,
            (o, a) => AdjacentOperatorTokensKernels.LaunchAdjacentOperatorTokensKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AdjacentOperatorTokens_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed) =>
        // The host cannot run the barrier: the twin without it has the same body
        RunAndCompare(managed, AdjacentOperatorTokensKernels.AdjacentOperatorTokens,
            (o, a) => AdjacentOperatorTokensKernels.LaunchAdjacentOperatorTokensAfterBarrierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    // On the managed path the called function has no copy (it touches no memory): the kernel calls the compiled method
    public void NegatedNegation_CalledDeviceFunctionWithoutBarrier_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, NegatedNegationKernels.NegatedNegation,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationCallKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AdjacentOperatorTokens_CalledDeviceFunctionWithoutBarrier_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AdjacentOperatorTokensKernels.AdjacentOperatorTokens,
            (o, a) => AdjacentOperatorTokensKernels.LaunchAdjacentOperatorTokensCallKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NegatedNegation_CalledFunctionThatCallsBarrierFunction_MatchesHostResult(bool managed) =>
        // The host cannot run the barrier: the twin calls the function without it
        RunAndCompare(managed, NegatedNegationKernels.NegatedNegationCallsFunctionHost,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationCallsFunctionKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NegatedNegation_ConstFieldOperandInKernelBody_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, NegatedNegationKernels.NegatedNegationConst,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationConstKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NegatedNegation_ConstFieldOperandInCalledDeviceFunction_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, NegatedNegationKernels.NegatedNegationConst,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationConstCallKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NegatedNegation_CallerOfBarrierFunctionWithoutSignPair_MatchesHostResult(bool managed) =>
        // A dropped parenthesis in the caller moves every element by exactly -1
        RunAndCompare(managed, NegatedNegationKernels.NegatedNegationCallsEchoHost,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationCallsEchoKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    private void CompareLongBoundary(bool managed, Action<long[], long[]> launch)
    {
        long[] input = new long[CSharp1And2Input.ThreadCount];
        long[] extremes = [long.MinValue, long.MaxValue, -1L, 0L, 1L, int.MinValue, int.MaxValue, long.MinValue + 1];
        extremes.CopyTo(input, 0);
        long[] expected = new long[input.Length];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = NegatedNegationKernels.NegatedNegationLongBoundary(t, input);
        }

        var output = new long[input.Length];
        Run(managed, () => launch(output, input));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NegatedNegation_LongExtremesInKernelBody_WrapsLikeCSharp(bool managed) =>
        CompareLongBoundary(managed,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationLongBoundaryBodyKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NegatedNegation_LongExtremesInCalledDeviceFunction_WrapsLikeCSharp(bool managed) =>
        CompareLongBoundary(managed,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationLongBoundaryCallKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    // One input array for the host and for the launch; it holds int.MinValue and int.MaxValue, so that the statements wrap
    private void CompareBoundary(bool managed, Action<int[], int[]> launch)
    {
        int[] input = CSharp1And2Input.Create();
        Assert.Contains(int.MinValue, input);
        Assert.Contains(int.MaxValue, input);
        int[] expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = NegatedNegationKernels.NegatedNegationBoundary(t, input);
        }

        var output = new int[CSharp1And2Input.ThreadCount];
        Run(managed, () => launch(output, input));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NegatedNegation_IntegerExtremesInCalledDeviceFunction_WrapsLikeCSharp(bool managed) =>
        CompareBoundary(managed,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationBoundaryKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NegatedNegation_IntegerExtremesInKernelBody_WrapsLikeCSharp(bool managed) =>
        CompareBoundary(managed,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationBoundaryBodyKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NegatedNegation_IntegerExtremesAfterBarrier_WrapsLikeCSharp(bool managed) =>
        CompareBoundary(managed,
            (o, a) => NegatedNegationKernels.LaunchNegatedNegationBoundaryAfterBarrierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NegativeOperandOfConstField_AdjacentSigns_MatchesHostResult(bool managed)
    {
        // The kernel of ConstFieldLiteralTests, run on the managed path as well: its managed copy once read "--x".
        // The expected ints are shared with NegativeOperand_DeviceExecution_DoesNotMergeWithOperator
        int x = 10;
        int[] ints = new int[6];
        long[] longs = new long[1];
        float[] singles = new float[2];

        Run(managed, () => ConstFieldLiteralKernels.LaunchNegativeOperandKernel(ints, longs, singles, [x], blockDimX: 1));

        Assert.Equal(ConstFieldLiteralTests.NegativeOperandExpectedInts(x), ints);
        Assert.Equal([x - ConstFieldLiteralKernels.NegativeLong], longs);
        Assert.Equal(
            Array.ConvertAll(
                new[] { -ConstFieldLiteralKernels.NegativeZeroSingle, 1.0f - -ConstFieldLiteralKernels.NegativeZeroSingle },
                BitConverter.SingleToInt32Bits),
            Array.ConvertAll(singles, BitConverter.SingleToInt32Bits));
    }
}
