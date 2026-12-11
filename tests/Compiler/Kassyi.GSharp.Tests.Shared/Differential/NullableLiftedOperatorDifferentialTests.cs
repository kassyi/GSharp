#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests of the lifted operators of <c>Nullable&lt;T&gt;</c>: the kernel runs its own C# as the oracle on
/// the managed, native and CUDA paths. The operands are null on some rows of the input, so a launch covers a null and a
/// value on either side.
/// </summary>
public class NullableLiftedOperatorDifferentialTests
{
    private const int Rows = 64;

    private static DifferentialCase Case(
        Int32RowsLaunch launch,
        string[] columns,
        Action<DiffBuffers, LaunchShape>? reference = null,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, columns, OutputPolicy.Exact),
            shapes: LaunchShapes.OneDimensionalMatrix(Rows),
            reference: reference,
            launchExpression: launchExpression);

    internal static readonly DifferentialCase s_arithmetic = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedArithmeticKernel,
        ["add", "subtract_one", "multiply", "divide", "remainder", "and", "or", "xor", "shift_left", "shift_right",
            "short_add", "null_literal_add"]);

    internal static readonly DifferentialCase s_comparison = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedComparisonKernel,
        ["less", "less_or_equal", "greater", "greater_or_equal", "equal", "not_equal", "less_than_constant",
            "equal_constant", "greater_than_null", "nan_equal", "nan_not_equal", "nan_less", "mixed_sign_equal",
            "mixed_sign_less"]);

    internal static readonly DifferentialCase s_booleanLogic = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedBooleanLogicKernel,
        ["and", "or", "xor", "equal_true", "not_equal_false", "equal_nullable", "and_true", "false_or"]);

    internal static readonly DifferentialCase s_limits = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedArithmeticAtTheLimitsKernel,
        ["max_plus_one", "min_minus_one", "max_times_two", "min_times_minus_one", "null_divided_by_zero",
            "short_max_plus_one", "byte_max_doubled"]);

    internal static readonly DifferentialCase s_operandOrder = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedOperandOrderKernel,
        ["sum", "arithmetic_order", "comparison_order_and_result"]);

    internal static readonly DifferentialCase s_splitByBarrier = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedOperandsSplitByBarrierKernel,
        ["sum", "less"],
        reference: static (buffers, shape) =>
        {
            // The kernel reaches Gpu.SyncThreads(), so C# cannot run it as its own oracle.
            var a = buffers.Get<int>("a");
            var dst = buffers.Get<int>("dst");
            static int? AfterBarrier(int digit, int value) => (value & 1) != 0 ? value + digit : null;
            for (int t = 0; t < shape.Rows; t++)
            {
                int x = a[t];
                int? sum = AfterBarrier(1, x) + AfterBarrier(2, x >> 1);
                bool less = AfterBarrier(3, x) < AfterBarrier(4, x >> 1);
                dst[t * 2] = sum ?? int.MinValue;
                dst[t * 2 + 1] = less ? 1 : 0;
            }
        });

    internal static readonly DifferentialCase s_convertedOperands = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedConvertedOperandsKernel,
        ["add_constant", "equal_constant", "constant_minus", "less", "multiply", "not_equal_constant", "add_nullable",
            "subtract_nullable", "equal_nullable"]);

    internal static readonly DifferentialCase s_castOperands = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedCastOperandsKernel,
        ["int_plus_one", "int_equal_zero", "float_plus_nullable", "uint_plus_one", "long_minus_one", "less_nullable"]);

    internal static readonly DifferentialCase s_nativeIntegerDivision = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedNativeIntegerDivisionKernel,
        ["quotient", "remainder"]);

    internal static readonly DifferentialCase s_nestedSplitByBarrier = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedNestedOperandsSplitByBarrierKernel,
        ["product", "chain", "less"],
        reference: static (buffers, shape) =>
        {
            // The kernel reaches Gpu.SyncThreads(), so C# cannot run it as its own oracle.
            var a = buffers.Get<int>("a");
            var dst = buffers.Get<int>("dst");
            static int? AfterBarrier(int digit, int value) => (value & 1) != 0 ? value + digit : null;
            static int Code(int? value) => value ?? int.MinValue;
            for (int t = 0; t < shape.Rows; t++)
            {
                int x = a[t];
                int? product = (AfterBarrier(1, x) + 1) * AfterBarrier(2, x >> 1);
                int? chain = (AfterBarrier(3, x) + AfterBarrier(4, x >> 1)) * AfterBarrier(5, x >> 2);
                bool less = (AfterBarrier(6, x) + 1) < AfterBarrier(7, x >> 1);
                dst[t * 3] = Code(product);
                dst[t * 3 + 1] = Code(chain);
                dst[t * 3 + 2] = less ? 1 : 0;
            }
        });

    internal static readonly DifferentialCase s_divisionAtTheMinimum = Case(
        NullableLiftedOperatorDifferentialKernels.LaunchLiftedDivisionAtTheMinimumKernel,
        ["int_quotient", "int_remainder", "long_quotient", "long_remainder", "null_divisor", "converted_divisor",
            "nested_divisor"],
        reference: static (buffers, shape) =>
        {
            // C# throws OverflowException for MinValue / -1; G# gives the GPU result (06_semantics.md), so the oracle
            // is written out: MinValue and 0, and null whenever an operand is.
            var dst = buffers.Get<int>("dst");
            for (int t = 0; t < shape.Rows; t++)
            {
                dst[t * 7] = int.MinValue;
                dst[t * 7 + 1] = 0;
                dst[t * 7 + 2] = 1;
                dst[t * 7 + 3] = 2;
                dst[t * 7 + 4] = 7;
                dst[t * 7 + 5] = int.MinValue;
                dst[t * 7 + 6] = int.MinValue;
            }
        });

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableOperations_LiftedArithmetic_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_arithmetic);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableOperations_LiftedComparison_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_comparison);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableOperations_LiftedBooleanLogic_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_booleanLogic);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableOperations_LiftedArithmeticAtTheLimits_WrapsAsCSharp() =>
        DifferentialRunner.Run(s_limits);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableOperations_LiftedOperandsWithSideEffects_EvaluateOnceLeftToRight() =>
        DifferentialRunner.Run(s_operandOrder);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableOperations_LiftedOperandsThatReachABarrier_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_splitByBarrier);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableOperations_LiftedOperandsThatAreConvertedValues_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_convertedOperands);

    // mutant: ClassifyOperand takes the inner value of an explicit cast (native and CUDA give -2147483647 for NaN)
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableOperations_LiftedOperandsCastExplicitlyFromFloatingPoint_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_castOperands);

    // mutant: PlanBinary rewrites a lifted nint? division (the generated managed C# fails with CS0266)
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableOperations_LiftedNativeIntegerDivision_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_nativeIntegerDivision);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableOperations_LiftedOperatorsNestedAroundBarriers_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_nestedSplitByBarrier);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void NullableOperations_LiftedDivisionOfTheMinimumByMinusOne_GivesTheGpuResultOnEveryPath() =>
        DifferentialRunner.Run(s_divisionAtTheMinimum);
}
