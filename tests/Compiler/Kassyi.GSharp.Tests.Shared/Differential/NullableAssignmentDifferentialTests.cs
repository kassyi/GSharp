#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests of the lifted unary operators, increments and compound assignments of <c>Nullable&lt;T&gt;</c>
/// variables: the kernel runs its own C# as the oracle on the managed, native and CUDA paths.
/// </summary>
public class NullableAssignmentDifferentialTests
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

    internal static readonly DifferentialCase s_unary = Case(
        NullableAssignmentDifferentialKernels.LaunchLiftedUnaryKernel,
        ["negate", "plus", "complement", "not", "short_negate", "double_negate", "uint_negate_has_value"]);

    internal static readonly DifferentialCase s_increment = Case(
        NullableAssignmentDifferentialKernels.LaunchLiftedIncrementKernel,
        ["postfix_value", "prefix_value", "after_increment", "postfix_decrement_value", "prefix_decrement_value",
            "after_decrement", "short_wraps", "byte_wraps"]);

    internal static readonly DifferentialCase s_compound = Case(
        NullableAssignmentDifferentialKernels.LaunchLiftedCompoundAssignmentKernel,
        ["add", "subtract", "multiply", "divide", "remainder", "shift", "bitwise", "narrow", "add_null",
            "reads_target_first", "boolean_logic", "double_add"]);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableOperations_LiftedUnary_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_unary);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableOperations_LiftedIncrementAndDecrement_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_increment);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableOperations_LiftedCompoundAssignment_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_compound);
}
