#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// Switch statements of C# 1 in device code (bool, ulong, enum, default in the middle, sections without break), run on the managed path and the native path of the project; the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp1And2SwitchTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchBool_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchBoolKernels.SwitchBool(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchBoolKernels.LaunchSwitchBoolKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchBool_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchBoolKernels.SwitchBool(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchBoolKernels.LaunchSwitchBoolAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchULong_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchULongKernels.SwitchULong(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchULongKernels.LaunchSwitchULongKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchULong_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchULongKernels.SwitchULong(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchULongKernels.LaunchSwitchULongAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchDefaultMiddle_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchDefaultMiddleKernels.SwitchDefaultMiddle(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchDefaultMiddleKernels.LaunchSwitchDefaultMiddleKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchDefaultMiddle_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchDefaultMiddleKernels.SwitchDefaultMiddle(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchDefaultMiddleKernels.LaunchSwitchDefaultMiddleAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchNoBreakReturnLast_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchNoBreakReturnLastKernels.SwitchNoBreakReturnLast(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchNoBreakReturnLastKernels.LaunchSwitchNoBreakReturnLastKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchNoBreakReturnLast_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchNoBreakReturnLastKernels.SwitchNoBreakReturnLast(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchNoBreakReturnLastKernels.LaunchSwitchNoBreakReturnLastAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchLoopContinue_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchLoopContinueKernels.SwitchLoopContinue(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchLoopContinueKernels.LaunchSwitchLoopContinueKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchLoopContinue_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchLoopContinueKernels.SwitchLoopContinue(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchLoopContinueKernels.LaunchSwitchLoopContinueAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchEnum_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchEnumKernels.SwitchEnum(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchEnumKernels.LaunchSwitchEnumKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchEnum_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SwitchEnumKernels.SwitchEnum(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchEnumKernels.LaunchSwitchEnumAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchThrowSection_SectionNotSelected_WritesTheDefaultSection(bool managed)
    {
        var a = new int[] { 0 };
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchThrowSectionKernels.LaunchSwitchThrowSectionKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        for (int t = 0; t < output.Length; t++)
        {
            Assert.Equal(t + 1, output[t]);
        }
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.SadPath)]
    public void SwitchThrowSection_SectionSelected_ThrowsInvalidOperationException(bool managed)
    {
        var a = new int[] { 1 };
        var output = new int[CSharp1And2Input.ThreadCount];

        var thrown = Record.Exception(() =>
            Run(managed, () => SwitchThrowSectionKernels.LaunchSwitchThrowSectionKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount)));

        if (thrown is SkipException)
        {
            throw thrown; // the managed case of a CUDA run is skipped by design: keep it a skip
        }

        Assert.IsType<InvalidOperationException>(thrown);
    }
}
