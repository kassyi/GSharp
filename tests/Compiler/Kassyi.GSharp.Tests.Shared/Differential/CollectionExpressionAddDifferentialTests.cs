#nullable enable

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests for collection expressions of a struct with <c>Add</c> in GPU code: every element reaches the
/// <c>Add</c> that C# binds, in the written order, on every path (#1984).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.HappyPath)]
public class CollectionExpressionAddDifferentialTests
{
    private const int Rows = 128;

    internal static readonly DifferentialCase s_collectionExpression = DiffCases.Create(
        CollectionExpressionAddDifferentialKernels.LaunchCollectionExpressionAddKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("xs", DiffValues.Int32(rng, rows))
            .Out<int>("r", rows, CollectionExpressionAddDifferentialKernels.Columns, OutputPolicy.Exact),
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r");

    // C# cannot run a kernel that reaches Gpu.SyncThreads()
    internal static readonly DifferentialCase s_acrossBarrier = DiffCases.Create(
        CollectionExpressionAddDifferentialKernels.LaunchCollectionExpressionAddAcrossBarrierKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("xs", DiffValues.Int32(rng, rows))
            .Out<int>("r", rows, CollectionExpressionAddDifferentialKernels.AcrossBarrierColumns, OutputPolicy.Exact),
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var r = b.Get<int>("r");
            var columns = CollectionExpressionAddDifferentialKernels.AcrossBarrierColumns.Length;
            for (var tid = 0; tid < xs.Length; tid++)
            {
                var x = xs[tid] & 0xFF;
                var o = tid * columns;
                r[o + 0] = (2 * x) + (2 * (x + 1));
                r[o + 1] = ((x & 15) * 16) + ((x + 1) & 15);
            }
        });

    // C# cannot run a kernel that reaches a warp shuffle, so the reference computes the exchange with the lane
    // tid ^ 1
    internal static readonly DifferentialCase s_suspendingElement = DiffCases.Create(
        CollectionExpressionAddDifferentialKernels.LaunchCollectionExpressionAddSuspendingKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("xs", DiffValues.Int32(rng, rows))
            .Out<int>("r", rows, CollectionExpressionAddDifferentialKernels.SuspendingColumns, OutputPolicy.Exact),
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var r = b.Get<int>("r");
            var columns = CollectionExpressionAddDifferentialKernels.SuspendingColumns.Length;
            for (var tid = 0; tid < xs.Length; tid++)
            {
                var p = xs[tid ^ 1] & 0xFF;
                var o = tid * columns;
                r[o + 0] = (2 * p) + 14;
                r[o + 1] = ((p & 15) * 16) + 7;
            }
        });

    [SkippableFact]
    public void CollectionExpressions_EveryForm_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_collectionExpression);

    [SkippableFact]
    public void CollectionExpressionAcrossBarrier_LiveAcrossSyncThreads_MatchTheReferenceOnEveryPath() =>
        DifferentialRunner.Run(s_acrossBarrier);

    [SkippableFact]
    public void CollectionExpressionSuspendingElement_FirstValue_MatchTheReferenceOnEveryPath() =>
        DifferentialRunner.Run(s_suspendingElement);
}
