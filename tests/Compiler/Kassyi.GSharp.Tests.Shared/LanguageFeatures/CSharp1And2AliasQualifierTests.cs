#nullable enable
using System;
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// The <c>Alias::Type</c> qualifier of a type, run on the managed path and the native path of the project; the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp1And2AliasQualifierTests : SpanKernelPathTestBase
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
    public void AliasQualifier_InKernelBody_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AliasQualifierKernels.AliasQualifier,
            (o, a) => AliasQualifierKernels.LaunchAliasQualifierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AliasQualifier_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AliasQualifierKernels.AliasQualifier,
            (o, a) => AliasQualifierKernels.LaunchAliasQualifierAfterBarrierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AliasQualifier_GenericTypeAfterBarrier_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AliasQualifierGenericKernels.AliasQualifierGeneric,
            (o, a) => AliasQualifierGenericKernels.LaunchAliasQualifierGenericAfterBarrierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AliasQualifier_CalledDeviceFunctionWithoutBarrier_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AliasQualifierKernels.AliasQualifier,
            (o, a) => AliasQualifierKernels.LaunchAliasQualifierCallKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AliasQualifier_NamesAfterBarrier_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AliasQualifierKernels.AliasQualifier,
            (o, a) => AliasQualifierKernels.LaunchAliasQualifierNamesAfterBarrierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AliasQualifier_InLoopWithBarrier_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AliasQualifierKernels.AliasQualifierInLoop,
            (o, a) => AliasQualifierKernels.LaunchAliasQualifierInBarrierLoopKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AliasQualifier_GenericCalledDeviceFunctionWithoutBarrier_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AliasQualifierGenericKernels.AliasQualifierGeneric,
            (o, a) => AliasQualifierGenericKernels.LaunchAliasQualifierGenericCallKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AliasQualifier_GenericNamesAfterBarrier_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AliasQualifierGenericKernels.AliasQualifierGeneric,
            (o, a) => AliasQualifierGenericKernels.LaunchAliasQualifierGenericNamesAfterBarrierKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AliasQualifier_GenericInKernelBody_MatchesHostResult(bool managed) =>
        RunAndCompare(managed, AliasQualifierGenericKernels.AliasQualifierGeneric,
            (o, a) => AliasQualifierGenericKernels.LaunchAliasQualifierGenericKernel(o, a, blockDimX: CSharp1And2Input.ThreadCount));
}
