#nullable enable
using Kassyi.GSharp.Tests.Infrastructure;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests for <see cref="StackLinqParameterDifferentialKernels"/>: a StackLinq query passed to a device
/// function gives the sum or count C# gives on every path, for queries of different types, an empty array, and a
/// function that also takes dynamic shared memory.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class StackLinqParameterDifferentialTests
{
    // Seed 0 is an array of four elements with negative ones, seed 1 an empty array
    internal static readonly DifferentialCase s_where = DiffCases.Create(
        StackLinqParameterDifferentialKernels.LaunchPositiveKernel,
        inputs: static (rng, _) => new DiffBuffers()
            .In("data", rng.Seed == 0 ? [3, -1, 4, -5] : Array.Empty<int>(), readOnly: true)
            .Out<int>("o", StackLinqParameterDifferentialKernels.Columns, OutputPolicy.Exact),
        shape: LaunchShapes.SingleThread(),
        inputName: "data",
        outputName: "o",
        seeds: [0, 1]);

    internal static readonly DifferentialCase s_select = DiffCases.Create(
        StackLinqParameterDifferentialKernels.LaunchSelectedKernel,
        inputs: static (rng, _) => new DiffBuffers()
            .In("data", rng.Seed == 0 ? [3, -1, 4, -5] : Array.Empty<int>(), readOnly: true)
            .Out<int>("o", StackLinqParameterDifferentialKernels.Columns, OutputPolicy.Exact),
        shape: LaunchShapes.SingleThread(),
        inputName: "data",
        outputName: "o",
        seeds: [0, 1]);

    internal static readonly DifferentialCase s_span = DiffCases.Create(
        StackLinqParameterDifferentialKernels.LaunchSpanKernel,
        inputs: static (rng, _) => new DiffBuffers()
            .In("data", rng.Seed == 0 ? [3, -1, 4, -5] : Array.Empty<int>(), readOnly: true)
            .Out<int>("o", StackLinqParameterDifferentialKernels.Columns, OutputPolicy.Exact),
        shape: LaunchShapes.SingleThread(),
        inputName: "data",
        outputName: "o",
        seeds: [0, 1]);

    internal static readonly DifferentialCase s_localFunction = DiffCases.Create(
        StackLinqParameterDifferentialKernels.LaunchLocalFunctionKernel,
        inputs: static (rng, _) => new DiffBuffers()
            .In("data", rng.Seed == 0 ? [3, -1, 4, -5] : Array.Empty<int>(), readOnly: true)
            .Out<int>("o", StackLinqParameterDifferentialKernels.Columns, OutputPolicy.Exact),
        shape: LaunchShapes.SingleThread(),
        inputName: "data",
        outputName: "o",
        seeds: [0, 1]);

    internal static readonly DifferentialCase s_count = DiffCases.Create(
        StackLinqParameterDifferentialKernels.LaunchCountKernel,
        inputs: static (rng, _) => new DiffBuffers()
            .In("data", rng.Seed == 0 ? [3, -1, 4, -5] : Array.Empty<int>(), readOnly: true)
            .Out<int>("o", StackLinqParameterDifferentialKernels.Columns, OutputPolicy.Exact),
        shape: LaunchShapes.SingleThread(),
        inputName: "data",
        outputName: "o",
        seeds: [0, 1]);

    [SkippableFact]
    public void Query_WhereOverArray_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_where);

    [SkippableFact]
    public void Query_SelectOverArray_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_select);

    [SkippableFact]
    public void Query_OverSpanAndArray_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_span);

    [SkippableFact]
    public void Query_ParameterOfALocalFunction_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_localFunction);

    [SkippableFact]
    public void Query_TwoQueriesOfDifferentTypes_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_count);

    // The values themselves, so a path that agrees with a wrong oracle cannot pass
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Kernel_QueryParameter_WritesTheSumsAndCounts()
    {
        int[] data = [3, -1, 4, -5];

        Assert.Equal([14, 0], Run((d, o) => StackLinqParameterDifferentialKernels.LaunchPositiveKernel(d, o), data));
        Assert.Equal([2, 0], Run((d, o) => StackLinqParameterDifferentialKernels.LaunchSelectedKernel(d, o), data));
        Assert.Equal([1, 7], Run((d, o) => StackLinqParameterDifferentialKernels.LaunchSpanKernel(d, o), data));
        Assert.Equal([44, 0], Run((d, o) => StackLinqParameterDifferentialKernels.LaunchCountKernel(d, o), data));
        Assert.Equal([1, 0], Run((d, o) => StackLinqParameterDifferentialKernels.LaunchSharedKernel(d, o, sharedMemBytes: 16), data));
        Assert.Equal([101, 0], Run((d, o) => StackLinqParameterDifferentialKernels.LaunchLocalFunctionKernel(d, o), data));
        Assert.Equal([7, 0], Run((d, o) => StackLinqParameterDifferentialKernels.LaunchPositiveKernel(d, o), []));
        Assert.Equal([0, 0], Run((d, o) => StackLinqParameterDifferentialKernels.LaunchCountKernel(d, o), []));
    }

    private static int[] Run(Action<int[], int[]> launch, int[] data)
    {
        var o = new int[StackLinqParameterDifferentialKernels.Columns];
        launch(data, o);
        return o;
    }
}
