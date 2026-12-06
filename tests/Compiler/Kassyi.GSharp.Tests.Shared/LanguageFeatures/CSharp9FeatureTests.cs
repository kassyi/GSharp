#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// C# 9 features (lambda discards, local function attributes, target-typed new and conditional, extended partial methods, init accessors, static lambdas), run on the managed path and on the native path of the project.
/// The expected value of each thread is the result of the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp9FeatureTests : LanguageFeatureTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaDiscardParameters_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            LambdaDiscardParametersKernels.Dev,
            (i, o) => LambdaDiscardParametersKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaDiscardParameters_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            LambdaDiscardParametersKernels.Dev,
            (i, o) => LambdaDiscardParametersKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalFunctionAttributes_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            LocalFunctionAttributesKernels.Dev,
            (i, o) => LocalFunctionAttributesKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalFunctionAttributes_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            LocalFunctionAttributesKernels.Dev,
            (i, o) => LocalFunctionAttributesKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedNewLocal_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedNewLocalKernels.Dev,
            (i, o) => TargetTypedNewLocalKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedNewLocal_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedNewLocalKernels.Dev,
            (i, o) => TargetTypedNewLocalKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedNewLocal_BarrierKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedNewLocalKernels.DevBarrier,
            (i, o) => TargetTypedNewLocalKernels.LaunchBarrierKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedNewContexts_ArgumentKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedNewContextsKernels.DevArgument,
            (i, o) => TargetTypedNewContextsKernels.LaunchArgumentKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedNewContexts_ReturnKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedNewContextsKernels.DevReturn,
            (i, o) => TargetTypedNewContextsKernels.LaunchReturnKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedNewContexts_ArrayKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedNewContextsKernels.DevArray,
            (i, o) => TargetTypedNewContextsKernels.LaunchArrayKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedNewContexts_ConditionalKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedNewContextsKernels.DevConditional,
            (i, o) => TargetTypedNewContextsKernels.LaunchConditionalKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedNewContexts_FieldInitKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedNewContextsKernels.DevFieldInit,
            (i, o) => TargetTypedNewContextsKernels.LaunchFieldInitKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedConditional_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedConditionalKernels.Dev,
            (i, o) => TargetTypedConditionalKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedConditional_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedConditionalKernels.Dev,
            (i, o) => TargetTypedConditionalKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TargetTypedConditional_BarrierKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            TargetTypedConditionalKernels.DevBarrier,
            (i, o) => TargetTypedConditionalKernels.LaunchBarrierKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ExtendedPartialMethods_PartialKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            ExtendedPartialMethodsKernels.Dev,
            (i, o) => ExtendedPartialMethodsKernels.LaunchPartialKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ExtendedPartialMethods_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            ExtendedPartialMethodsKernels.Dev,
            (i, o) => ExtendedPartialMethodsKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void InitOnlySetters_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            InitOnlySettersKernels.Dev,
            (i, o) => InitOnlySettersKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void InitOnlySetters_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            InitOnlySettersKernels.Dev,
            (i, o) => InitOnlySettersKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void InitOnlySetters_BarrierKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            InitOnlySettersKernels.DevBarrier,
            (i, o) => InitOnlySettersKernels.LaunchBarrierKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StaticLambdas_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            StaticLambdasKernels.Dev,
            (i, o) => StaticLambdasKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StaticLambdas_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            StaticLambdasKernels.Dev,
            (i, o) => StaticLambdasKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StaticLambdas_BarrierKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            StaticLambdasKernels.DevBarrier,
            (i, o) => StaticLambdasKernels.LaunchBarrierKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SizeofInExpression_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SizeofInExpressionKernels.Dev,
            (i, o) => SizeofInExpressionKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SizeofInExpression_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            SizeofInExpressionKernels.Dev,
            (i, o) => SizeofInExpressionKernels.LaunchDeviceKernel(i, o, blockDimX: Count));
}
