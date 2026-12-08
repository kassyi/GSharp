#nullable enable
using System.Runtime.CompilerServices;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests of C# forms that the C++ output writes by its own rule (<see cref="CSharpFormsDifferentialKernels"/>):
/// each kernel runs on every path against the sequential C# oracle.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
public class CSharpFormsDifferentialTests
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

    internal static readonly DifferentialCase s_fixedString = Case(
        CSharpFormsDifferentialKernels.LaunchFixedStringKernel,
        CSharpFormsDifferentialKernels.FixedStringColumns);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Fixed_OverAString_ReadsTheUtf16CodeUnitsOnEveryPath() => DifferentialRunner.Run(s_fixedString);
}
