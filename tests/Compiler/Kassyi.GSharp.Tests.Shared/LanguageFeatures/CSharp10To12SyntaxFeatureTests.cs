#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Syntax features of C# 10 to 12 that device code runs as C# defines them, on the managed path and on the native
/// path of the project: the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp10To12SyntaxFeatureTests : CSharp10To12FeatureTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Lambda_NaturalType_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchLambdaNaturalTypeKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.LambdaNaturalType);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void MethodGroup_NaturalTypeAndConversion_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchMethodGroupNaturalTypeKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.MethodGroupNaturalType);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Lambda_Attributes_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchLambdaAttributesKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.LambdaAttributes);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Lambda_ExplicitReturnType_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchLambdaReturnTypeKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.LambdaReturnType);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Lambda_DefaultParameterValues_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchLambdaDefaultParameterKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.LambdaDefaultParameter);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ConstantStrings_InterpolatedAndMultiLineHoles_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchConstantStringsKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.ConstantStrings);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RawStringLiteral_SingleAndMultiLine_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchRawStringLiteralKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.RawStrings);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CallerArgumentExpression_ExpressionText_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchCallerArgumentExpressionKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.CallerArgument);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Deconstruction_MixedDeclarationAndAssignment_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchMixedDeconstructionKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.MixedDeconstruction);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LineDirective_SpanMappingAndHidden_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchLineDirectiveKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.LineDirectives);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ScopedParameter_SpanAndRef_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchScopedParameterKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.ScopedParameters);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GenericAttribute_OnKernelAndDeviceFunction_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchGenericAttributeKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.GenericAttribute);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Nameof_ParameterInAttributeAndInstanceMember_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchNameofKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.Nameof);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingAlias_BuiltinArrayNullableAndStruct_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchUsingAliasKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.UsingAlias);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingAlias_PointerType_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchUsingPointerAliasKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.UsingPointerAlias);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpression_ArraySpanAndArgument_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchCollectionExpressionKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.CollectionExpressions);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void CollectionExpression_EmptySpanAndReadOnlySpan_HasLengthZero(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchEmptySpanCollectionKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.EmptyCollectionExpressions);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RefReadonlyParameter_RefAndInArguments_MatchesHostResult(bool managed) =>
        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchRefReadonlyParameterKernel(output, blockDimX: ThreadCount),
            CSharp10To12SyntaxFeatureKernels.RefReadonlyParameters);

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RefReadonlyParameter_KernelParameterPassedWithIn_MatchesHostResult(bool managed)
    {
        int seed = 1000;

        AssertMatchesHost(
            managed,
            output => CSharp10To12SyntaxFeatureKernels.LaunchRefReadonlyKernelParameterKernel(output, in seed, blockDimX: ThreadCount),
            static t => 1000 + t - 16);
    }
}
