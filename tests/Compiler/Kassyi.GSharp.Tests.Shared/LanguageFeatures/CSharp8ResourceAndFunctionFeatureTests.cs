#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// C# 8 features about resources and nested functions (using declarations, static local functions, name shadowing, nested stackalloc), run on the managed path and on the native path of the project.
/// The expected value of each thread is the result of the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp8ResourceAndFunctionFeatureTests : LanguageFeatureTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingDeclaration_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            UsingDeclarationKernels.Dev,
            (i, o) => UsingDeclarationKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingDeclaration_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            UsingDeclarationKernels.Dev,
            (i, o) => UsingDeclarationKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingDeclarationRefStruct_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            UsingDeclarationRefStructKernels.Dev,
            (i, o) => UsingDeclarationRefStructKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingDeclarationRefStruct_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            UsingDeclarationRefStructKernels.Dev,
            (i, o) => UsingDeclarationRefStructKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StaticLocalFunction_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            StaticLocalFunctionKernels.Dev,
            (i, o) => StaticLocalFunctionKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StaticLocalFunction_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            StaticLocalFunctionKernels.Dev,
            (i, o) => StaticLocalFunctionKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StaticLocalFunction_BarrierKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            StaticLocalFunctionKernels.Dev,
            (i, o) => StaticLocalFunctionKernels.LaunchBarrierKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NameShadowingNestedFunctions_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NameShadowingNestedFunctionsKernels.Dev,
            (i, o) => NameShadowingNestedFunctionsKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NameShadowingNestedFunctions_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NameShadowingNestedFunctionsKernels.Dev,
            (i, o) => NameShadowingNestedFunctionsKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NestedStackalloc_ConditionalKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NestedStackallocKernels.DevConditional,
            (i, o) => NestedStackallocKernels.LaunchConditionalKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NestedStackalloc_ArgumentKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NestedStackallocKernels.DevArgument,
            (i, o) => NestedStackallocKernels.LaunchArgumentKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NestedStackalloc_ConditionalDeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NestedStackallocKernels.DevConditional,
            (i, o) => NestedStackallocKernels.LaunchConditionalDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NestedStackalloc_ArgumentDeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NestedStackallocKernels.DevArgument,
            (i, o) => NestedStackallocKernels.LaunchArgumentDeviceKernel(i, o, blockDimX: Count));
}
