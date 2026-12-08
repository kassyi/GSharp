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
        RunAndCompare(managed, NegatedNegationKernels.NegatedNegation, // the host cannot run the barrier: the twin without it has the same body
            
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
        RunAndCompare(managed, AdjacentOperatorTokensKernels.AdjacentOperatorTokens, // the host cannot run the barrier: the twin without it has the same body
            
            (o, a) => AdjacentOperatorTokensKernels.LaunchAdjacentOperatorTokensAfterBarrierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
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
    [Scenario(TestScenario.Boundary)]
    public void NegatedNegation_IntegerExtremesAsOperand_WrapsLikeCSharp(bool managed)
    {
        // The input holds int.MinValue and int.MaxValue; the host evaluates the same statements, which wrap
        int[] expected = new int[CSharp1And2Input.ThreadCount];
        int[] input = CSharp1And2Input.Create();
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = NegatedNegationKernels.NegatedNegationBoundary(t, input);
        }
        Assert.Contains(int.MinValue, input);

        var output = new int[CSharp1And2Input.ThreadCount];
        Run(managed, () => NegatedNegationKernels.LaunchNegatedNegationBoundaryKernel(output, CSharp1And2Input.Create(), blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NegativeOperandOfConstField_AdjacentSigns_MatchesHostResult(bool managed)
    {
        // The kernel of ConstFieldLiteralTests, run on the managed path as well: its managed copy once read "--x"
        int x = 10;
        int[] ints = new int[6];
        long[] longs = new long[1];
        float[] singles = new float[2];

        Run(managed, () => ConstFieldLiteralKernels.LaunchNegativeOperandKernel(ints, longs, singles, [x], blockDimX: 1));

        Assert.Equal(
            [
                x - ConstFieldLiteralKernels.Negative,
                x - -5,
                - -x,
                x + +x,
                x - -x * 2,
                x - - -x
            ],
            ints);
    }
}
