#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// C# 8 switch expressions, verbatim interpolated messages and the is patterns that device code accepts, run on the managed path and on the native path of the project.
/// The expected value of each thread is the result of the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp8SwitchAndPatternFeatureTests : LanguageFeatureTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprEnum_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprEnumKernels.Dev,
            (i, o) => SwitchExprEnumKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprEnum_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprEnumKernels.Dev,
            (i, o) => SwitchExprEnumKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprNamedConst_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprNamedConstKernels.Dev,
            (i, o) => SwitchExprNamedConstKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprNamedConst_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprNamedConstKernels.Dev,
            (i, o) => SwitchExprNamedConstKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprNamedConst_StmtKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprNamedConstKernels.DevStmt,
            (i, o) => SwitchExprNamedConstKernels.LaunchStmtKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprThrowArm_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprThrowArmKernels.Dev,
            (i, o) => SwitchExprThrowArmKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprThrowArm_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprThrowArmKernels.Dev,
            (i, o) => SwitchExprThrowArmKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprMixedArms_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprMixedArmsKernels.Dev,
            (i, o) => SwitchExprMixedArmsKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprNullable_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprNullableKernels.Dev,
            (i, o) => SwitchExprNullableKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprNullable_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprNullableKernels.Dev,
            (i, o) => SwitchExprNullableKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExprTypes_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SwitchExprTypesKernels.Dev,
            (i, o) => SwitchExprTypesKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void InterpolatedVerbatimThrow_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            InterpolatedVerbatimThrowKernels.Dev,
            (i, o) => InterpolatedVerbatimThrowKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void InterpolatedVerbatimThrow_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            InterpolatedVerbatimThrowKernels.Dev,
            (i, o) => InterpolatedVerbatimThrowKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IsPatternBasic_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            IsPatternBasicKernels.Dev,
            (i, o) => IsPatternBasicKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IsPatternBasic_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            IsPatternBasicKernels.Dev,
            (i, o) => IsPatternBasicKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IsPatternEmpty_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            IsPatternEmptyKernels.Dev,
            (i, o) => IsPatternEmptyKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IsPatternEmpty_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            IsPatternEmptyKernels.Dev,
            (i, o) => IsPatternEmptyKernels.LaunchDeviceKernel(i, o, blockDimX: Count));
}
