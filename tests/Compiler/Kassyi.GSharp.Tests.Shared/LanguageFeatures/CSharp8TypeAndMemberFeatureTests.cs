#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// C# 8 features about types and members (nullable references, readonly members, unmanaged constructed types, notnull structs), run on the managed path and on the native path of the project.
/// The expected value of each thread is the result of the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp8TypeAndMemberFeatureTests : LanguageFeatureTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UnmanagedConstructedType_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            UnmanagedConstructedTypeKernels.Dev,
            (i, o) => UnmanagedConstructedTypeKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UnmanagedConstructedType_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            UnmanagedConstructedTypeKernels.Dev,
            (i, o) => UnmanagedConstructedTypeKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ObsoleteOnPropertyAccessor_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            ObsoleteOnPropertyAccessorKernels.Dev,
            (i, o) => ObsoleteOnPropertyAccessorKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ObsoleteOnPropertyAccessor_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            ObsoleteOnPropertyAccessorKernels.Dev,
            (i, o) => ObsoleteOnPropertyAccessorKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ReadOnlyMembers_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            ReadOnlyMembersKernels.Dev,
            (i, o) => ReadOnlyMembersKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ReadOnlyMembers_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            ReadOnlyMembersKernels.Dev,
            (i, o) => ReadOnlyMembersKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ReadOnlyMembers_BarrierKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            ReadOnlyMembersKernels.Dev,
            (i, o) => ReadOnlyMembersKernels.LaunchBarrierKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NotNullConstraintStruct_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NotNullConstraintStructKernels.Dev,
            (i, o) => NotNullConstraintStructKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NotNullConstraintStruct_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NotNullConstraintStructKernels.Dev,
            (i, o) => NotNullConstraintStructKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableRefTypes_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NullableRefTypesKernels.Dev,
            (i, o) => NullableRefTypesKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableRefTypes_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NullableRefTypesKernels.Dev,
            (i, o) => NullableRefTypesKernels.LaunchDeviceKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NullCoalesceAssignElement_InlineKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NullCoalesceAssignElementKernels.Dev,
            (i, o) => NullCoalesceAssignElementKernels.LaunchInlineKernel(i, o, blockDimX: Count));

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NullCoalesceAssignElement_DeviceKernel_MatchesHostResult(bool managed) =>
        Check(
            managed,
            NullCoalesceAssignElementKernels.Dev,
            (i, o) => NullCoalesceAssignElementKernels.LaunchDeviceKernel(i, o, blockDimX: Count));
}
