#nullable enable
using System;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests of the null-conditional access that ends in an element, a field or a property behind its binding
/// (<see cref="ConditionalAccessBindingKernels"/>). The managed path must build, evaluate the receiver once and the rest
/// only for a receiver that is not null, and give what the native path and the C# oracle give.
/// </summary>
public class ConditionalAccessBindingTests
{
    private const int Rows = 64;

    private static DifferentialCase Case(string kernel, string[] columns, Action<DiffBuffers, LaunchShape> launch) =>
        new(DiffKernelNames.Of(typeof(ConditionalAccessBindingKernels), kernel))
        {
            Shapes = LaunchShapes.OneDimensionalMatrix(Rows),
            Inputs = (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, columns, OutputPolicy.Exact),
            Launch = launch,
            OracleIsLaunch = true,
        };

    private static BindingHolder Holder() =>
        new()
        {
            Items = [10, 11, 12],
            Cells =
            [
                new BindingOuter { Tag = 1, Cell = new BindingInner { Raw = 2 } },
                new BindingOuter { Tag = 3, Cell = new BindingInner { Raw = 4 } }
            ]
        };

    // Fresh for each launch: the kernels write into them. Tag = 100 + i, Cell.Raw = 1000 + i
    private static BindingOuter[] Outers(int rows)
    {
        var items = new BindingOuter[rows];
        for (int i = 0; i < rows; i++)
        {
            items[i] = new BindingOuter { Tag = 100 + i, Cell = new BindingInner { Raw = 1000 + i } };
        }

        return items;
    }

    private static int[] Values(int rows)
    {
        var values = new int[rows];
        for (int i = 0; i < rows; i++)
        {
            values[i] = 50 + 3 * i;
        }

        return values;
    }

    // 1 to 4, the divisors of the rows
    private static int[] Divisors(int rows)
    {
        var divisors = new int[rows];
        for (int i = 0; i < rows; i++)
        {
            divisors[i] = 1 + i % 4;
        }

        return divisors;
    }

    internal static readonly DifferentialCase s_read = Case(
        nameof(ConditionalAccessBindingKernels.ReadKernel),
        ConditionalAccessBindingKernels.ReadColumns,
        static (b, s) => ConditionalAccessBindingKernels.LaunchReadKernel(
            b.Get<int>("a"),
            Holder(),
            new BindingNest { H = Holder(), Plain = Holder() },
            new BindingNest { H = null, Plain = Holder() },
            b.Get<int>("dst"),
            s.Rows,
            gridDimX: s.GridX,
            blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_write = Case(
        nameof(ConditionalAccessBindingKernels.WriteKernel),
        ConditionalAccessBindingKernels.WriteColumns,
        static (b, s) => ConditionalAccessBindingKernels.LaunchWriteKernel(
            b.Get<int>("a"), Outers(s.Rows), b.Get<int>("dst"), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_element = Case(
        nameof(ConditionalAccessBindingKernels.ElementKernel),
        ConditionalAccessBindingKernels.ElementColumns,
        static (b, s) => ConditionalAccessBindingKernels.LaunchElementKernel(
            b.Get<int>("a"), Values(s.Rows), Divisors(s.Rows), b.Get<int>("dst"), s.Rows,
            gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_evaluationOnce = Case(
        nameof(ConditionalAccessBindingKernels.EvaluationOnceKernel),
        ConditionalAccessBindingKernels.EvaluationColumns,
        static (b, s) => ConditionalAccessBindingKernels.LaunchEvaluationOnceKernel(
            b.Get<int>("a"), Holder(), Outers(s.Rows), b.Get<int>("dst"), s.Rows,
            gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_statementForms = Case(
        nameof(ConditionalAccessBindingKernels.StatementFormsKernel),
        ConditionalAccessBindingKernels.StatementColumns,
        static (b, s) => ConditionalAccessBindingKernels.LaunchStatementFormsKernel(
            b.Get<int>("a"), Outers(s.Rows), b.Get<int>("dst"), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void ConditionalAccess_ElementFieldOrPropertyBehindABinding_ReadsOnlyForANonNullReceiver() =>
        DifferentialRunner.Run(s_read);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void ConditionalAccess_AssignmentBehindABinding_WritesOnlyForANonNullReceiver() =>
        DifferentialRunner.Run(s_write);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ConditionalAccess_ElementOfAnArrayCompoundAssigned_MatchesTheOracle() =>
        DifferentialRunner.Run(s_element);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ConditionalAccess_ReceiverAndIndexWithSideEffects_EvaluateReceiverOnceAndIndexOnlyIfNotNull() =>
        DifferentialRunner.Run(s_evaluationOnce);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ConditionalAccess_AssignmentAsAnArrowBodyAndAForIterator_RunsOnlyForANonNullReceiver() =>
        DifferentialRunner.Run(s_statementForms);
}
