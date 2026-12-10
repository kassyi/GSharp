using System;
using System.Collections.Generic;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// <c>Math.DivRem(a, b, out remainder)</c> of <c>int</c> and <c>long</c> gives the quotient and the remainder of C# on
/// every path, and the checks of <c>/</c> and <c>%</c> (#2124 (Math.DivRem, BigMul, MaxMagnitude, MinMagnitude,
/// CopySign, ILogB and Math.Sign of float and double have no device mapping)): a zero divisor throws
/// <see cref="DivideByZeroException"/>, and <c>MinValue / -1</c> gives the GPU result, <c>(MinValue, 0)</c>, where .NET
/// throws <see cref="OverflowException"/>. The tuple overloads wait for tuple expressions in device code.
/// </summary>
/// <remarks>
/// The process has one device error slot, so the class runs alone (<see cref="TestCollections.DeviceExclusive"/>).
/// </remarks>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class MathDivRemTests : TranspilerTestBase
{
    // mutant: __gsharp_divrem_out_i32 with the remainder a - (a / b + 1) * b
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_Int32_GivesQuotientAndRemainder(bool forceManaged)
    {
        int[] a = [-7, 7, 7, -7, 0, 100];
        int[] b = [2, -2, 2, -2, 5, 3];
        var quotient = new int[a.Length];
        var remainder = new int[a.Length];

        Run(forceManaged, () => MathDivRemKernels.LaunchDivRemInt32Kernel(a, b, quotient, remainder,
            blockDimX: (uint)a.Length));

        Assert.Equal([-3, -3, 3, 3, 0, 33], quotient);
        Assert.Equal([-1, 1, 1, -1, 0, 1], remainder);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_Int64_GivesQuotientAndRemainder(bool forceManaged)
    {
        long[] a = [-7, 7, 1L << 40, long.MaxValue];
        long[] b = [2, -2, 3, long.MinValue];
        var quotient = new long[a.Length];
        var remainder = new long[a.Length];

        Run(forceManaged, () => MathDivRemKernels.LaunchDivRemInt64Kernel(a, b, quotient, remainder,
            blockDimX: (uint)a.Length));

        for (int i = 0; i < a.Length; i++)
        {
            Assert.Equal(Math.DivRem(a[i], b[i], out long expectedRemainder), quotient[i]);
            Assert.Equal(expectedRemainder, remainder[i]);
        }
    }

    // mutant: IntegerDivision.hpp without the b == -1 branch of __gsharp_divrem_out_i32 (the native process ends on x86
    // idiv); ManagedDivision.PlanDivRem answering null (the managed path throws OverflowException)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_MinValueByMinusOne_GivesTheGpuResult(bool forceManaged)
    {
        int[] a = [int.MinValue, int.MinValue, int.MinValue];
        int[] b = [-1, 1, int.MinValue];
        var quotient = new int[a.Length];
        var remainder = new int[a.Length];
        long[] wideA = [long.MinValue, long.MinValue, 9L];
        long[] wideB = [-1, 1, -1];
        var wideQuotient = new long[wideA.Length];
        var wideRemainder = new long[wideA.Length];

        Run(forceManaged, () =>
        {
            MathDivRemKernels.LaunchDivRemInt32Kernel(a, b, quotient, remainder, blockDimX: (uint)a.Length);
            MathDivRemKernels.LaunchDivRemInt64Kernel(wideA, wideB, wideQuotient, wideRemainder,
                blockDimX: (uint)wideA.Length);
        });

        Assert.Equal([int.MinValue, int.MinValue, 1], quotient);
        Assert.Equal([0, 0, 0], remainder);
        Assert.Equal([long.MinValue, long.MinValue, -9L], wideQuotient);
        Assert.Equal([0L, 0L, 0L], wideRemainder);
    }

    // The plain form (a proven divisor) divides without a check
    // mutant: MathDivRemTranspilerRule.Decide answering DivisionCheck.None for every call (a zero divisor then ends the
    // process, and MinValue / -1 is not covered by this test, which uses the constant 7)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_ConstantDivisor_GivesQuotientAndRemainder(bool forceManaged)
    {
        int[] a = [int.MinValue, int.MaxValue, -15, 0];
        var quotient = new int[a.Length];
        var remainder = new int[a.Length];

        Run(forceManaged, () => MathDivRemKernels.LaunchDivRemConstantDivisorKernel(a, quotient, remainder,
            blockDimX: (uint)a.Length));

        for (int i = 0; i < a.Length; i++)
        {
            Assert.Equal(Math.DivRem(a[i], 7, out int expectedRemainder), quotient[i]);
            Assert.Equal(expectedRemainder, remainder[i]);
        }
    }

    // mutant: __gsharp_divrem_out_i32 without the __GSHARP_DIVISOR_CHECK line
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_ZeroDivisor_ThrowsDivideByZeroException(bool forceManaged)
    {
        int[] a = [10, 99, 30];
        int[] b = [1, 0, 3];
        var quotient = new int[3];
        var remainder = new int[3];

        var exception = Assert.Throws<DivideByZeroException>(
            () => Run(forceManaged, () => MathDivRemKernels.LaunchDivRemInt32Kernel(a, b, quotient, remainder,
                blockDimX: 3))
        );

        Assert.StartsWith("Attempted to divide by zero.", exception.Message);
        Assert.Equal(10, quotient[0]);
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_LongZeroDivisor_ThrowsDivideByZeroException(bool forceManaged)
    {
        long[] a = [10L, 99L];
        long[] b = [0L, 1L];
        var quotient = new long[2];
        var remainder = new long[2];

        Assert.Throws<DivideByZeroException>(
            () => Run(forceManaged, () => MathDivRemKernels.LaunchDivRemInt64Kernel(a, b, quotient, remainder,
                blockDimX: 2))
        );
    }

    // The remainder goes to the element or the variable that is also the dividend: C# reads the operands before the call
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_RemainderIntoTheDividend_ReadsTheOperandsFirst(bool forceManaged)
    {
        int[] a = [17, -17, int.MinValue];
        int[] b = [5, 5, -1];
        var quotient = new int[3];

        Run(forceManaged, () => MathDivRemKernels.LaunchDivRemIntoElementKernel(a, b, quotient, blockDimX: 3));

        Assert.Equal([3, -3, int.MinValue], quotient);
        Assert.Equal([2, -2, 0], a);

        int[] x = [17, -17, int.MinValue];
        var quotientOfVariable = new int[3];
        var remainderOfVariable = new int[3];

        Run(forceManaged, () => MathDivRemKernels.LaunchDivRemIntoOperandKernel(x, b, quotientOfVariable,
            remainderOfVariable, blockDimX: 3));

        Assert.Equal([3, -3, int.MinValue], quotientOfVariable);
        Assert.Equal([2, -2, 0], remainderOfVariable);
    }

    // mutant: MathDivRemTranspilerRule writing the arguments in the order of the parameters (a before b)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_NamedArguments_EvaluateInTheOrderWritten(bool forceManaged)
    {
        var log = new int[3];
        var result = new int[3];

        Run(forceManaged, () => MathDivRemKernels.LaunchDivRemEvaluationOrderKernel(log, result, blockDimX: 1));

        Assert.Equal([7, 100, 2], log);
        Assert.Equal(14, result[1]);
        Assert.Equal(2, result[2]);
    }

    // mutant: ManagedDivision.PlanDivRem reading the dividend from the first argument written (the managed path throws
    // OverflowException for MinValue / -1)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_NamedArgumentsMinusOneFirst_GivesTheGpuResult(bool forceManaged)
    {
        int[] a = [int.MinValue, 10];
        var quotient = new int[2];
        var remainder = new int[2];

        Run(forceManaged, () => MathDivRemKernels.LaunchDivRemNamedMinusOneKernel(a, quotient, remainder,
            blockDimX: 2));

        Assert.Equal([int.MinValue, -10], quotient);
        Assert.Equal([0, 0], remainder);
    }

    // mutant: MathDivRemTranspilerRule.Decide reading the divisor from the second argument written (the call then
    // takes the unchecked form, and the native process ends on the zero divisor)
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DivRem_NamedArgumentsDivisorFirst_ThrowsDivideByZeroException(bool forceManaged)
    {
        int[] divisor = [0];
        var quotient = new int[1];
        var remainder = new int[1];

        Assert.Throws<DivideByZeroException>(
            () => Run(forceManaged, () => MathDivRemKernels.LaunchDivRemNamedDivisorKernel(divisor, quotient,
                remainder, blockDimX: 1))
        );
    }

    // The managed path exists only on the CPU dialects
    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
