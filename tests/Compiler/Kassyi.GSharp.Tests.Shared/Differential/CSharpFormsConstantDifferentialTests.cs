#nullable enable
using System.Runtime.CompilerServices;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests of C# forms that the C++ output writes by its own rule (<see cref="CSharpFormsConstantDifferentialKernels"/>):
/// each kernel runs on every path against the sequential C# oracle.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
public class CSharpFormsConstantDifferentialTests
{
    private const int Rows = 64;

    private static DifferentialCase Case(
        Int32RowsLaunch launch,
        string[] columns,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, columns, OutputPolicy.Exact),
            shapes: LaunchShapes.OneDimensionalMatrix(Rows),
            launchExpression: launchExpression);

    internal static readonly DifferentialCase s_isConstantName = Case(
        CSharpFormsConstantDifferentialKernels.LaunchIsConstantNameKernel,
        CSharpFormsConstantDifferentialKernels.IsConstantColumns);

    internal static readonly DifferentialCase s_optionalDefault = Case(
        CSharpFormsConstantDifferentialKernels.LaunchOptionalDefaultKernel,
        CSharpFormsConstantDifferentialKernels.OptionalColumns);

    internal static readonly DifferentialCase s_pointerSwitch = Case(
        CSharpFormsConstantDifferentialKernels.LaunchPointerSwitchKernel,
        CSharpFormsConstantDifferentialKernels.PointerSwitchColumns);

    internal static readonly DifferentialCase s_optionalExtra = Case(
        CSharpFormsConstantDifferentialKernels.LaunchOptionalExtraKernel,
        CSharpFormsConstantDifferentialKernels.OptionalExtraColumns);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IsTest_ConstantWrittenAsAName_ComparesTheValueOnEveryPath() =>
        DifferentialRunner.Run(s_isConstantName);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OptionalParameter_OmittedDefaultOfAnyForm_HasTheCSharpValueOnEveryPath() =>
        DifferentialRunner.Run(s_optionalDefault);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExpression_PointerWithNullArm_MatchesOnlyANullPointerOnEveryPath() =>
        DifferentialRunner.Run(s_pointerSwitch);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OptionalParameter_NullableEnumNegativeZeroAndLocalFunction_HaveTheCSharpValueOnEveryPath() =>
        DifferentialRunner.Run(s_optionalExtra);

    // The oracle runs the same kernel as C#, so a wrong result on all paths would still pass; these values are what C#
    // gives for w = 2 (the constant), 5 and 3 (NaN)
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsConstantNameKernel_KnownInputs_GivesTheCSharpValues()
    {
        int[] a = [2, 5, 3, 0];
        var dst = new int[a.Length * CSharpFormsConstantDifferentialKernels.IsConstantColumns.Length];

        CSharpFormsConstantDifferentialKernels.LaunchIsConstantNameKernel(a, dst, a.Length, blockDimX: (uint)a.Length);

        int columns = CSharpFormsConstantDifferentialKernels.IsConstantColumns.Length;
        // w = 2: local, field, long (no), nullable (even) and the operand evaluated once (Step gives 3, not Two)
        Assert.Equal(1, dst[0]);
        Assert.Equal(1, dst[1]);
        Assert.Equal(0, dst[2]);
        Assert.Equal(1, dst[5]);
        Assert.Equal(3, dst[7]);
        // w = 5: a value that is none of the constants, and int.MinValue is chosen
        Assert.Equal(0, dst[columns + 0]);
        Assert.Equal(0, dst[columns + 1]);
        Assert.Equal(1, dst[columns + 10]);
        // w = 3: the long constant and NaN match, and the other constants do not
        Assert.Equal(1, dst[(2 * columns) + 3]);
        Assert.Equal(1, dst[(2 * columns) + 6]);
        Assert.Equal(0, dst[(2 * columns) + 0]);
        // w = 0: the operand Step(ref k) is 1 and k is 1, so the column is 1
        Assert.Equal(1, dst[(3 * columns) + 7]);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void OptionalExtraKernel_KnownInputs_GivesTheCSharpValues()
    {
        int[] a = [4];
        var dst = new int[CSharpFormsConstantDifferentialKernels.OptionalExtraColumns.Length];

        CSharpFormsConstantDifferentialKernels.LaunchOptionalExtraKernel(a, dst, a.Length, blockDimX: 1);

        // x = 5: the nullable default is Green (1) and null (-x); -0.0 is negative; ulong.MaxValue is kept; the local
        // function adds Blue (2) and long.MinValue >> 62 (-2); the library adds Blue, -2 and 15, then Red, -2 and 15
        Assert.Equal([6, -5, 1, 5, 5, 20 + 18], dst);
    }
}
