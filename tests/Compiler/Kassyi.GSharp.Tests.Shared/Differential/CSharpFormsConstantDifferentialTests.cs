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

    internal static readonly DifferentialCase s_pointerSwitch = Case(
        CSharpFormsConstantDifferentialKernels.LaunchPointerSwitchKernel,
        CSharpFormsConstantDifferentialKernels.PointerSwitchColumns);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IsTest_ConstantWrittenAsAName_ComparesTheValueOnEveryPath() =>
        DifferentialRunner.Run(s_isConstantName);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExpression_PointerWithNullArm_MatchesOnlyANullPointerOnEveryPath() =>
        DifferentialRunner.Run(s_pointerSwitch);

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
}
