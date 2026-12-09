using System;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Differential;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// <c>Math.Sign</c> of a <c>float</c> or <c>double</c> gives -1, 0 or 1 as .NET does, and throws
/// <see cref="ArithmeticException"/> (not a type derived from it) for NaN on the managed path, the native CPU build and
/// the checked CUDA build (#2124 (Math.DivRem, BigMul, MaxMagnitude, MinMagnitude, CopySign, ILogB and Math.Sign of
/// float and double have no device mapping)). The release CUDA build does not test for NaN (semantics charter
/// section 3), so what it gives for NaN is not a contract: the test only checks that it does not stop the thread.
/// </summary>
/// <remarks>
/// The process has one device error slot, so the class runs alone (<see cref="TestCollections.DeviceExclusive"/>).
/// </remarks>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class MathSignFloatTests : TranspilerTestBase
{
    private const string NaNMessage = "Function does not accept floating point Not-a-Number values.";

    // mutant: __gsharp_sign_f64 with x >= 0 for the positive test (-0.0 gives 1)
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_FiniteAndZero_GivesTheSign(bool forceManaged)
    {
        double[] doubles = [-2.5, 0.0, -0.0, 3.0, double.PositiveInfinity, double.NegativeInfinity, double.Epsilon,
            -double.Epsilon, double.MaxValue, double.MinValue];
        float[] singles = [-2.5f, 0.0f, -0.0f, 3.0f, float.PositiveInfinity, float.NegativeInfinity, float.Epsilon,
            -float.Epsilon, float.MaxValue, float.MinValue];
        var doubleResult = new int[doubles.Length * 2];
        var singleResult = new int[singles.Length * 3];

        Run(forceManaged, () =>
        {
            MathSignFloatKernels.LaunchSignDoubleKernel(doubles, doubleResult, blockDimX: (uint)doubles.Length);
            MathSignFloatKernels.LaunchSignSingleKernel(singles, singleResult, blockDimX: (uint)singles.Length);
        });

        Assert.Equal([-1, -1, 0, 0, 0, 0, 1, 1, 1, 1, -1, -1, 1, 1, -1, -1, 1, 1, -1, -1], doubleResult);
        Assert.Equal(
            [-1, -1, -1, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, -1, -1, -1, 1, 1, 1, -1, -1, -1, 1, 1, 1, -1, -1, -1],
            singleResult);
    }

    // mutant: the site of MathSignFloatTranspilerRule registered with System.OverflowException; the NaN test removed
    // from __GSHARP_SIGN_NAN_CHECK for the CPU
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_NaN_ThrowsArithmeticException(bool forceManaged)
    {
        Skip.If(IsCudaDialect && !DiffPaths.IsCudaCheckedBuild,
            "The release CUDA build does not test for NaN (semantics charter section 3).");
        double[] values = [1.0, double.NaN, -1.0];
        var result = new int[values.Length * 2];

        var exception = Assert.Throws<ArithmeticException>(
            () => Run(forceManaged, () => MathSignFloatKernels.LaunchSignDoubleKernel(values, result, blockDimX: 3))
        );

        Assert.StartsWith(NaNMessage, exception.Message);
    }

    // mutant: the NaN test removed from __gsharp_sign_f32 only (the double test above does not reach it)
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_SingleNaN_ThrowsArithmeticException(bool forceManaged)
    {
        Skip.If(IsCudaDialect && !DiffPaths.IsCudaCheckedBuild,
            "The release CUDA build does not test for NaN (semantics charter section 3).");
        float[] values = [1.0f, float.NaN];
        var result = new int[values.Length * 3];

        var exception = Assert.Throws<ArithmeticException>(
            () => Run(forceManaged, () => MathSignFloatKernels.LaunchSignSingleKernel(values, result, blockDimX: 2))
        );

        Assert.StartsWith(NaNMessage, exception.Message);
    }

    // A device function has no error site table, so the native builds report the place in the message and cannot give
    // back the type of the exception (the limit of a throw statement there); the managed path throws the exact type
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_NaNInDeviceFunction_Throws(bool forceManaged)
    {
        Skip.If(IsCudaDialect && !DiffPaths.IsCudaCheckedBuild,
            "The release CUDA build does not test for NaN (semantics charter section 3).");
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");
        double[] values = [double.NaN];
        var result = new int[1];

        var exception = Assert.ThrowsAny<Exception>(
            () => Run(forceManaged, () => MathSignFloatKernels.LaunchSignInDeviceFunctionKernel(values, result,
                blockDimX: 1))
        );

        if (forceManaged)
        {
            Assert.IsType<ArithmeticException>(exception);
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Sign_FiniteInDeviceFunction_GivesTheSign(bool forceManaged)
    {
        double[] values = [-4.0, 0.0, 9.5];
        var result = new int[3];

        Run(forceManaged, () => MathSignFloatKernels.LaunchSignInDeviceFunctionKernel(values, result, blockDimX: 3));

        Assert.Equal([-1, 0, 1], result);
    }

    // mutant: __GSHARP_SIGN_NAN_CHECK of the CUDA build without the GSHARP_CHECKED test (release CUDA stops the thread)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Sign_NaN_ReleaseCuda_DoesNotTrap()
    {
        Skip.IfNot(IsCudaDialect && !DiffPaths.IsCudaCheckedBuild, "Only the release CUDA build is checked here.");
        double[] values = [double.NaN, 2.0];
        var result = new int[values.Length * 2];

        MathSignFloatKernels.LaunchSignDoubleKernel(values, result, blockDimX: 2);

        // Only the thread that sees a finite value is checked: the value for NaN is not a contract
        Assert.Equal([1, 1], [result[2], result[3]]);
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
