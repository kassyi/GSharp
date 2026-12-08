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

    internal static readonly DifferentialCase s_refLocalFor = Case(
        CSharpFormsDifferentialKernels.LaunchRefLocalForKernel,
        CSharpFormsDifferentialKernels.RefLocalForColumns);

    internal static readonly DifferentialCase s_outVarInitializer = Case(
        CSharpFormsDifferentialKernels.LaunchOutVarInitializerKernel,
        CSharpFormsDifferentialKernels.OutVarInitializerColumns);

    internal static readonly DifferentialCase s_fieldInitializerName = Case(
        CSharpFormsDifferentialKernels.LaunchFieldInitializerNameKernel,
        CSharpFormsDifferentialKernels.ConstructorColumns);

    internal static readonly DifferentialCase s_scopedRefFor = Case(
        CSharpFormsDifferentialKernels.LaunchScopedRefForKernel,
        CSharpFormsDifferentialKernels.ScopedRefForColumns);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Fixed_OverAString_ReadsTheUtf16CodeUnitsOnEveryPath() => DifferentialRunner.Run(s_fixedString);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ForStatement_RefLocalRebound_UpdatesEachReferentOnEveryPath() =>
        DifferentialRunner.Run(s_refLocalFor);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void OutVar_InConstructorAndFieldInitializer_IsDeclaredOnEveryPath() =>
        DifferentialRunner.Run(s_outVarInitializer);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void OutVar_FieldInitializerNamedAsAConstructorParameter_IsDeclaredOnEveryPath() =>
        DifferentialRunner.Run(s_fieldInitializerName);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ForStatement_ScopedRefLocal_UpdatesTheReferentOnEveryPath() => DifferentialRunner.Run(s_scopedRefFor);
}
