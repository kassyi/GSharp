#nullable enable
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A <c>goto</c> that jumps back once inside nested <c>Gpu.ForUnroll</c> bodies gives the value C# gives, on the
/// managed, native and CUDA paths (#641). Before the fix the native and CUDA builds failed on a label defined twice.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
public class NestedUnrollLabelDifferentialTests
{
    private const int Rows = 64;

    internal static readonly DifferentialCase s_nestedUnrollGotoOnce = DiffCases.Create(
        NestedUnrollLabelDifferentialKernels.LaunchNestedUnrollGotoOnce,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("xs", DiffValues.Int32(rng, rows))
            .Out<int>("r", rows, OutputPolicy.Exact),
        shape: LaunchShape.ForRows(Rows, blockX: 32),
        inputName: "xs",
        outputName: "r");

    [SkippableFact]
    public void NestedUnrollGotoOnce_MatchesOracle() =>
        DifferentialRunner.Run(s_nestedUnrollGotoOnce);
}
