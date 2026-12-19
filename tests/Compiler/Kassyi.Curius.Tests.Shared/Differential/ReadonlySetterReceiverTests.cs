#nullable enable
using System;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests of the assignment of a property whose set accessor is readonly, through a variable that C# does not
/// let a method change (<see cref="ReadonlySetterReceiverKernels"/>): each form of assignment, each kind of receiver, and a
/// getter that changes the struct. The managed path must build, and write what the native path and the C# oracle write.
/// </summary>
public class ReadonlySetterReceiverTests
{
    private const int Rows = 32;
    private const int Columns = 8;

    // The cell of slot i writes element i of the array that every cell holds
    private static ReadonlySetterCell[] Cells(int[] data, int rows)
    {
        var cells = new ReadonlySetterCell[rows * Columns];
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i] = new ReadonlySetterCell { Data = data, Slot = i };
        }

        return cells;
    }

    private static DifferentialCase Case(string kernel, Action<DiffBuffers, LaunchShape> launch) =>
        new(DiffKernelNames.Of(typeof(ReadonlySetterReceiverKernels), kernel))
        {
            Shapes = LaunchShapes.OneDimensionalMatrix(Rows),
            Inputs = static (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, ReadonlySetterReceiverKernels.Columns, OutputPolicy.Exact),
            Launch = launch,
            OracleIsLaunch = true,
        };

    internal static readonly DifferentialCase s_inParameter = Case(
        nameof(ReadonlySetterReceiverKernels.InParameterKernel),
        static (b, s) => ReadonlySetterReceiverKernels.LaunchInParameterKernel(
            b.Get<int>("a"), Cells(b.Get<int>("dst"), s.Rows), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_eachReceiver = Case(
        nameof(ReadonlySetterReceiverKernels.EachReceiverKernel),
        static (b, s) => ReadonlySetterReceiverKernels.LaunchEachReceiverKernel(
            b.Get<int>("a"), Cells(b.Get<int>("dst"), s.Rows), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    internal static readonly DifferentialCase s_mutatingGetter = Case(
        nameof(ReadonlySetterReceiverKernels.MutatingGetterKernel),
        static (b, s) => ReadonlySetterReceiverKernels.LaunchMutatingGetterKernel(
            b.Get<int>("a"), Cells(b.Get<int>("dst"), s.Rows), s.Rows, gridDimX: s.GridX, blockDimX: s.BlockX));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void ReadonlySetter_InParameter_WritesThroughTheArray() => DifferentialRunner.Run(s_inParameter);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ReadonlySetter_EachReadonlyReceiver_WritesThroughTheArray() => DifferentialRunner.Run(s_eachReceiver);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ReadonlySetter_CompoundWithMutatingGetter_RunsTheGetterOnTheWritableVariable() =>
        DifferentialRunner.Run(s_mutatingGetter);
}
