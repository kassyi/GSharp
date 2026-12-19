#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryGenericOperatorKernels"/> on CUDA and on both CPU paths: a <c>SharedMemory&lt;T&gt;</c>
/// declared in a conversion or a truth operator of a generic struct is one buffer per closed struct type, the same on
/// the GPU and on the CPU paths.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryGenericOperatorTests : TranspilerTestBase
{
    private static int[] Lanes(int first, int step = 1) =>
        Enumerable.Range(0, 32).Select(lane => first + (step * lane)).ToArray();

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitConversion_TwoClosedTypes_KeepSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchExplicitConversionKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ImplicitConversion_DeclaredWithAnInitializer_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchImplicitConversionDeclarationKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ImplicitConversion_PassedAsAnArgument_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchImplicitConversionArgumentKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ImplicitConversion_ReturnedFromADeviceFunction_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchImplicitConversionReturnKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ImplicitConversion_OperandOfABinaryOperatorAndAssignedValue_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchImplicitConversionOperandKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitConversion_InsideADeviceFunction_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchConversionInDeviceFunctionKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitConversion_TwoClosedTypesInOneExpression_EachKeepsItsMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchTwoClosedTypesInOneExpressionKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(300, 2), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitConversion_OfACreation_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchCastOfCreationKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void CastToLong_ThroughTheImplicitConversion_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchCastThroughImplicitConversionKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void TruthTest_InIfStatements_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchTruthInConditionKernel(output, blockDimX: 32));

        Assert.Equal(Enumerable.Repeat(4, 32).ToArray(), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void TruthTest_InWhileDoAndForLoops_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchTruthInLoopsKernel(output, blockDimX: 32));

        Assert.Equal(Enumerable.Repeat(2010, 32).ToArray(), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void TruthTest_InAConditionalExpression_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchTruthInConditionalExpressionKernel(output, blockDimX: 32));

        Assert.Equal(Enumerable.Repeat(3010, 32).ToArray(), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Conversion_ToTheGenericStruct_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchConversionToTheStructKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ImplicitConversion_LiftedToANullable_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchLiftedConversionKernel(output, blockDimX: 32));

        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Conversion_OfAParenthesizedOperand_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchParenthesizedOperandKernel(output, blockDimX: 32));

        // read is the byte buffer of the lane (100 + lane); bad and other return 0 when they store
        Assert.Equal(Lanes(100), output);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void TruthTest_OfAParenthesizedOperand_KeepsSeparateMemory(bool forceManaged)
    {
        EnsureCapability(DialectCapabilities.SharedMemory);
        var output = new int[32];

        Run(forceManaged, () => SharedMemoryGenericOperatorKernels.LaunchParenthesizedTruthKernel(output, blockDimX: 32));

        // The byte buffer holds 600 (true, 1); the short buffer holds 1 (false, 0); reading the byte buffer again is
        // true (100)
        Assert.Equal(Enumerable.Repeat(101, 32).ToArray(), output);
    }

    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
