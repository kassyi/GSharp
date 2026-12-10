#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// The input and the launch shape that the delegate kernels share: one 16-bit-wide integer per thread, and an output
/// of one row of columns per thread.
/// </summary>
internal static class DelegateDifferentialCases
{
    private const int Rows = 64;

    internal static DifferentialCase Case(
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
}

/// <summary>
/// <c>Func</c> and <c>Action</c> keep the order of their type arguments: the result of <c>Func&lt;int, long&gt;</c> is a
/// <c>long</c>, and its argument an <c>int</c>. The oracle is the kernel's own C# body.
/// </summary>
public class DelegateTypeArgumentOrderDifferentialTests
{
    internal static readonly DifferentialCase s_typeArgumentOrder = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchTypeArgumentOrderKernel,
        ["wide_result", "wide_result_two_arguments", "wide_argument", "float_argument", "bool_result", "struct_result", "own_delegate_wide_result", "action_two_arguments"]);

    internal static readonly DifferentialCase s_typeArgumentOrderDeviceFunction = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchTypeArgumentOrderDeviceFunctionKernel,
        ["value"]);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_ResultTypeDiffersFromArgumentType_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_typeArgumentOrder);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_ResultTypeDiffersFromArgumentTypeInADeviceFunction_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_typeArgumentOrderDeviceFunction);
}
