#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests of the comparison of tuples (<c>==</c> and <c>!=</c>) and of tuple literals with
/// <c>Nullable</c> elements; the oracle is the C# the kernel is written in.
/// </summary>
public class TupleLiteralDifferentialTests
{
    private const int Rows = 441;

    internal static readonly DifferentialCase s_comparison = new(
        $"{nameof(TupleLiteralDifferentialKernels)}.{nameof(TupleLiteralDifferentialKernels.TupleComparison)}")
    {
        Shapes = LaunchShapes.OneDimensionalMatrix(Rows),
        Inputs = static (rng, rows) =>
        {
            var (valsA, valsB) = DiffValues.Int32Pairs(rng, rows);
            var hasA = new int[rows];
            var hasB = new int[rows];
            for (int k = 0; k < rows; k++)
            {
                // Cycle through (0,0), (1,0), (0,1), (1,1) so both operands are null and present together
                hasA[k] = rng.IsBoundarySeed ? (k % 3 == 0 ? 0 : 1) : (rng.NextBool() ? 1 : 0);
                hasB[k] = rng.IsBoundarySeed ? ((k / 3) % 3 == 0 ? 0 : 1) : (rng.NextBool() ? 1 : 0);
                if (rng.IsBoundarySeed && k % 5 == 0)
                {
                    // Equal values with different presence: the HasValue test must tell them apart
                    valsB[k] = valsA[k];
                }
            }

            return new DiffBuffers()
                .In("hasA", hasA)
                .In("valsA", valsA)
                .In("hasB", hasB)
                .In("valsB", valsB)
                .Out<int>("r", rows, TupleLiteralDifferentialKernels.ComparisonColumns, OutputPolicy.Exact);
        },
        Launch = static (b, s) => TupleLiteralDifferentialKernels.LaunchTupleComparison(
            operands: new NullablePairOperands
            {
                FirstPresence = b.Get<int>("hasA"),
                FirstValues = b.Get<int>("valsA"),
                SecondPresence = b.Get<int>("hasB"),
                SecondValues = b.Get<int>("valsB"),
            },
            results: b.Get<int>("r"),
            gridDimX: s.GridX,
            blockDimX: s.BlockX),
        OracleIsLaunch = true,
    };

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void TupleComparison_NullableMixedSignAndEvaluationOrder_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_comparison);
}
