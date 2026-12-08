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
        RunAndCompare(managed, AdjacentOperatorTokensKernels.AdjacentOperatorTokens,
            (o, a) => AdjacentOperatorTokensKernels.LaunchAdjacentOperatorTokensAfterBarrierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));
}
