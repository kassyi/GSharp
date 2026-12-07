#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Type-level features of C# 10 to 12 that device code runs as C# defines them, on the managed path and on the native
/// path of the project: the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp10To12TypeFeatureTests : CSharp10To12FeatureTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ReadonlyRecordStruct_ConstructorAndWith_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchReadonlyRecordStructKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.ReadonlyRecord);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RecordStruct_InitPropertyAndObjectInitializer_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchRecordStructInitKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.InitRecord);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RecordStruct_PositionalParameterMatchedByField_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchRecordStructPositionalFieldKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.FieldRecord);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RecordStruct_DeclaredToStringAndPrintMembers_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchRecordStructToStringKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.LabelledRecord);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void WithExpression_PlainReadonlyAndNestedStructs_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchWithExpressionStructKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.WithOnStructs);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StructFieldInitializers_DeclaredConstructorAndDefault_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchStructFieldInitializerKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.InitializedFields);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AutoDefaultStruct_ConstructorOverVariableWithValues_ReadsZero(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchAutoDefaultStructKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.AutoDefault);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RequiredMembers_ObjectInitializers_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchRequiredMembersKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.RequiredMembers);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void InlineArray_StructFieldWithStructElements_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchInlineArrayStructKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.InlineArrayStruct);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StaticMethodImplementingStaticAbstract_CalledByTypeName_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchStaticAbstractMemberKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.StaticAbstract);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GlobalUsing_StaticImportAndAlias_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchGlobalUsingKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.GlobalUsing);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NativeInteger_NintNuintAndIntPtrArithmetic_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchNativeIntegerKernel(output, blockDimX: ThreadCount),
            CSharp10To12TypeFeatureKernels.NativeInteger);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NativeInteger_ParameterAndSumAboveFourGigabytes_MatchesHostResult(bool managed)
    {
        nint seed = (nint)3_000_000_000L;

        AssertMatchesHost(
            managed,
            output => CSharp10To12TypeFeatureKernels.LaunchNativeIntegerParameterKernel(output, seed, blockDimX: ThreadCount),
            t =>
            {
                nint v = seed + ((nint)t << 33);
                return (int)(v >> 33) * 1000 + (int)((v >> 10) & 0xFFFF);
            });
    }
}
