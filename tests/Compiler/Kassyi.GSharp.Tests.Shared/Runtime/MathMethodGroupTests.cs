using System;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Differential;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// <c>Math.DivRem</c> and <c>Math.Sign</c> of a <c>float</c> or <c>double</c> named as a method group and converted
/// to a delegate give the result and the errors of a direct call (#2124 (Math.DivRem, BigMul, MaxMagnitude,
/// MinMagnitude, CopySign, ILogB and Math.Sign of float and double have no device mapping)). The Prelude functions
/// take the place of the error as a template argument, so the name of the function alone is not a delegate: the
/// native build stopped on it without a diagnostic of G#.
/// </summary>
/// <remarks>
/// The process has one device error slot, so the class runs alone (<see cref="TestCollections.DeviceExclusive"/>).
/// A subnormal value is not among the inputs: what a comparison inside a C++ lambda does with it is a separate
/// question that these tests do not ask.
/// </remarks>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class MathMethodGroupTests : TranspilerTestBase
{
    private const string NaNMessage = "Function does not accept floating point Not-a-Number values.";

    // mutant: MathMethodGroupEmitter.TryAppend answering false (the name of the template function is written, and the
    // native build of this project stops)
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_DoubleMethodGroups_GiveTheSign(bool forceManaged)
    {
        double[] values = [-2.5, 0.0, -0.0, 3.0, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue,
            double.MinValue];
        var result = new int[values.Length * 2];

        Run(forceManaged,
            () => MathMethodGroupKernels.LaunchSignDoubleGroupKernel(values, result, blockDimX: (uint)values.Length));

        for (var i = 0; i < values.Length; i++)
        {
            Assert.Equal(Math.Sign(values[i]), result[i * 2]);
            Assert.Equal(Math.Sign(values[i]), result[i * 2 + 1]);
        }
    }

    // A result cut to the argument type (Func<A, R> written as A(R)) gives 0 for 0.5 and 1 for 3.0 but -1 for -0.5 only
    // by chance, so the inputs include values between -1 and 1
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_DoubleGroupAsFunc_GivesTheSign(bool forceManaged)
    {
        double[] values = [0.5, -0.5, 0.0, -0.0, 3.0, -2.5, double.Epsilon, -double.Epsilon, double.PositiveInfinity,
            double.NegativeInfinity];
        var result = new int[values.Length];

        Run(forceManaged,
            () => MathMethodGroupKernels.LaunchSignDoubleFuncKernel(values, result, blockDimX: (uint)values.Length));

        Assert.Equal([1, -1, 0, 0, 1, -1, 1, -1, 1, -1], result);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_SingleMethodGroups_GiveTheSign(bool forceManaged)
    {
        float[] values = [-2.5f, 0.0f, -0.0f, 3.0f, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue,
            float.MinValue];
        var result = new int[values.Length * 3];

        Run(forceManaged,
            () => MathMethodGroupKernels.LaunchSignSingleGroupKernel(values, result, blockDimX: (uint)values.Length));

        for (var i = 0; i < values.Length; i++)
        {
            Assert.Equal(Math.Sign(values[i]), result[i * 3]);
            Assert.Equal(Math.Sign(values[i]), result[i * 3 + 1]);
            Assert.Equal(Math.Sign(values[i]), result[i * 3 + 2]);
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_MethodGroupAsStackLinqSelector_SumsTheSigns(bool forceManaged)
    {
        double[] values = [-4.0, 0.0, 9.5, 2.0, -1.0, -3.0];
        var result = new int[2];

        Run(forceManaged,
            () => MathMethodGroupKernels.LaunchSignStackLinqKernel(values, result, blockDimX: 2));

        Assert.Equal([-1, -1], result);
    }

    // mutant: the site of MathSignFloatTranspilerRule.PlanSite registered with System.OverflowException
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_NaNThroughAMethodGroup_ThrowsArithmeticException(bool forceManaged)
    {
        Skip.If(IsCudaDialect && !DiffPaths.IsCudaCheckedBuild,
            "The release CUDA build does not test for NaN (semantics charter section 3).");
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");
        double[] values = [1.0, double.NaN];
        var result = new int[values.Length * 2];

        var exception = Assert.Throws<ArithmeticException>(
            () => Run(forceManaged,
                () => MathMethodGroupKernels.LaunchSignDoubleGroupKernel(values, result, blockDimX: 2))
        );

        Assert.StartsWith(NaNMessage, exception.Message);
    }

    // mutant: MathMethodGroupEmitter.TryAppend writing __gsharp_divrem_out_i32 for the long form
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_Int32MethodGroup_GivesQuotientAndRemainder(bool forceManaged)
    {
        int[] a = [-7, 7, 7, -7, 0, 100, int.MaxValue];
        int[] b = [2, -2, 2, -2, 5, 3, -1];
        var quotient = new int[a.Length];
        var remainder = new int[a.Length];

        Run(forceManaged, () => MathMethodGroupKernels.LaunchDivRemInt32GroupKernel(a, b, quotient, remainder,
            blockDimX: (uint)a.Length));

        for (var i = 0; i < a.Length; i++)
        {
            Assert.Equal(Math.DivRem(a[i], b[i], out var expectedRemainder), quotient[i]);
            Assert.Equal(expectedRemainder, remainder[i]);
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_Int64MethodGroup_GivesQuotientAndRemainder(bool forceManaged)
    {
        long[] a = [-7, 7, 1L << 40, long.MaxValue];
        long[] b = [2, -2, 3, long.MinValue];
        var quotient = new long[a.Length];
        var remainder = new long[a.Length];

        Run(forceManaged, () => MathMethodGroupKernels.LaunchDivRemInt64GroupKernel(a, b, quotient, remainder,
            blockDimX: (uint)a.Length));

        for (var i = 0; i < a.Length; i++)
        {
            Assert.Equal(Math.DivRem(a[i], b[i], out var expectedRemainder), quotient[i]);
            Assert.Equal(expectedRemainder, remainder[i]);
        }
    }

    // mutant: ManagedDivision.PlanDivRemMethodGroup answering null (the managed path throws OverflowException)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_MethodGroupMinValueByMinusOne_GivesTheGpuResult(bool forceManaged)
    {
        int[] a = [int.MinValue, int.MinValue];
        int[] b = [-1, 1];
        var quotient = new int[2];
        var remainder = new int[2];

        Run(forceManaged, () => MathMethodGroupKernels.LaunchDivRemInt32GroupKernel(a, b, quotient, remainder,
            blockDimX: 2));

        Assert.Equal([int.MinValue, int.MinValue], quotient);
        Assert.Equal([0, 0], remainder);
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_MethodGroupZeroDivisor_ThrowsDivideByZeroException(bool forceManaged)
    {
        int[] a = [10, 99];
        int[] b = [1, 0];
        var quotient = new int[2];
        var remainder = new int[2];

        var exception = Assert.Throws<DivideByZeroException>(
            () => Run(forceManaged, () => MathMethodGroupKernels.LaunchDivRemInt32GroupKernel(a, b, quotient,
                remainder, blockDimX: 2))
        );

        Assert.StartsWith("Attempted to divide by zero.", exception.Message);
    }

    // mutant: MathMethodGroupEmitter writing [&](auto x) closures (a variable that holds one cannot be assigned
    // another, and the arms of ?: have two types)
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_ReassignedGroup_GivesTheSign(bool forceManaged)
    {
        double[] values = [-2.5, 0.0, 3.0];
        var result = new int[values.Length];

        Run(forceManaged,
            () => MathMethodGroupKernels.LaunchSignReassignedGroupKernel(values, result, blockDimX: 3));

        Assert.Equal([-1, 0, 1], result);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_ConditionalOfTwoGroups_GivesTheSign(bool forceManaged)
    {
        double[] values = [-2.5, 0.0, 3.0, -2.5];
        int[] flag = [1, 1, 0, 0];
        var result = new int[values.Length];

        Run(forceManaged,
            () => MathMethodGroupKernels.LaunchSignConditionalGroupsKernel(values, flag, result, blockDimX: 4));

        Assert.Equal([-1, 0, 1, -1], result);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_ConditionalOfGroupAndDeviceFunction_PicksTheArm(bool forceManaged)
    {
        double[] values = [3.0, 3.0, -2.5, -2.5];
        int[] flag = [1, 0, 1, 0];
        var result = new int[values.Length];

        Run(forceManaged,
            () => MathMethodGroupKernels.LaunchSignMixedGroupsKernel(values, flag, result, blockDimX: 4));

        Assert.Equal([1, -1, -1, -1], result);
    }

    // mutant: IdentifierNameTranspiler trying TryAppendUnqualifiedIntrinsic before MathMethodGroupEmitter (the native
    // build stops: the function name alone converts to no delegate)
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_GroupNamedThroughUsingStatic_GivesTheSign(bool forceManaged)
    {
        double[] values = [-2.5, 0.0, 3.0];
        var result = new int[values.Length];

        Run(forceManaged,
            () => MathMethodGroupSimpleNameKernels.LaunchSignDoubleSimpleNameKernel(values, result, blockDimX: 3));

        Assert.Equal([-1, 0, 1], result);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_GroupNamedThroughUsingStatic_GivesTheGpuResult(bool forceManaged)
    {
        int[] a = [int.MinValue, 7, -7];
        int[] b = [-1, 2, 2];
        var quotient = new int[3];
        var remainder = new int[3];

        Run(forceManaged, () => MathMethodGroupSimpleNameKernels.LaunchDivRemSimpleNameKernel(a, b, quotient,
            remainder, blockDimX: 3));

        Assert.Equal([int.MinValue, 3, -3], quotient);
        Assert.Equal([0, 1, -1], remainder);
    }

    // mutant: ManagedRewriteClassifier without the DivRem method group case (the device function has no managed
    // version, and the managed path throws OverflowException)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_GroupInsideADeviceFunction_GivesTheGpuResult(bool forceManaged)
    {
        int[] a = [int.MinValue, 7];
        int[] b = [-1, 2];
        var quotient = new int[2];
        var remainder = new int[2];

        Run(forceManaged, () => MathMethodGroupKernels.LaunchDivRemGroupInDeviceFunctionKernel(a, b, quotient,
            remainder, blockDimX: 2));

        Assert.Equal([int.MinValue, 3], quotient);
        Assert.Equal([0, 1], remainder);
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
