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

    internal static readonly DifferentialCase s_pointerSwitch = Case(
        CSharpFormsConstantDifferentialKernels.LaunchPointerSwitchKernel,
        CSharpFormsConstantDifferentialKernels.PointerSwitchColumns);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExpression_PointerWithNullArm_MatchesOnlyANullPointerOnEveryPath() =>
        DifferentialRunner.Run(s_pointerSwitch);
}
