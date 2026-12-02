#nullable enable
using System;
using Kassyi.GSharp.Tests.Infrastructure;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests for <see cref="StringParameterDifferentialKernels"/>: a string parameter of a device function
/// holds what C# holds on every path (UTF-16 code units, null, the caller-info values), and a null string or an index
/// outside the string fails as C# does.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class StringParameterDifferentialTests
{
    private static DifferentialCase Case(int[] seeds) => DiffCases.Create(
        StringParameterDifferentialKernels.LaunchStringKernel,
        inputs: static (rng, _) => new DiffBuffers()
            .In("mode", new[] { rng.Seed }, readOnly: true)
            .Out<int>("o", StringParameterDifferentialKernels.Columns, OutputPolicy.Exact),
        shape: LaunchShapes.SingleThread(),
        inputName: "mode",
        outputName: "o",
        seeds: seeds,
        oracleExceptions: OracleExceptionMode.MatchOracle);

    // 0: Length and an unused parameter; 1: a character above ASCII; 6: an embedded zero, a lone surrogate, the empty
    // string; 7: == and != with null; 9: null tests; 10: foreach; 11: ?? and default arguments
    internal static readonly DifferentialCase s_values = Case([0, 1, 6, 7, 9, 10, 11, 12]);

    // The caller-info values are what C# passes at the call (the member, the file, the argument expression)
    internal static readonly DifferentialCase s_callerInfo = Case([2]);

    // 3 and 4 pick "ab" or "c" in a conditional
    internal static readonly DifferentialCase s_conditional = Case([3, 4]);

    // 5: a null string reaches text.Length (NullReferenceException); 8: an index outside the string
    internal static readonly DifferentialCase s_failures = Case([5, 8, 13]);

    [SkippableFact]
    public void Parameter_ConstantNullAndParameterValues_ReadAsCSharpReadsThemOnEveryPath() =>
        DifferentialRunner.Run(s_values);

    [SkippableFact]
    public void Parameter_CallerInfoArguments_AreTheValuesCSharpPassesOnEveryPath() =>
        DifferentialRunner.Run(s_callerInfo);

    [SkippableFact]
    public void Parameter_ConditionalOfConstants_PicksTheBranchOnEveryPath() =>
        DifferentialRunner.Run(s_conditional);

    [SkippableFact]
    public void Parameter_NullOrOutOfRangeIndex_FailsAsCSharpDoesOnEveryPath() =>
        DifferentialRunner.Run(s_failures);

    // The values themselves, so a path that agrees with a wrong oracle cannot pass
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Kernel_ConstantStrings_WritesTheUtf16Values()
    {
        Assert.Equal([3, 1, 0, 0], Run(0));
        Assert.Equal([0xE9, 0, 0, 0], Run(1));
        Assert.Equal([3, 0xD800, 0, 0], Run(6));
        Assert.Equal([1, 1, 0, 1], Run(7));
        Assert.Equal([1, 0, 1, 3], Run(9));
        Assert.Equal([195, 0, 0, 0], Run(10));
        Assert.Equal([2, 3, 4, 1], Run(11));
        Assert.Equal([1, 97, 0, 0], Run(12));
    }

    // The caller-info arguments are the member name, a file path and the argument expression of the call
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Kernel_CallerInfoArguments_WritesTheValuesCSharpPasses()
    {
        var o = Run(2);

        Assert.Equal(nameof(StringParameterDifferentialKernels.StringKernel).Length, o[0]);
        Assert.Equal(StringParameterDifferentialKernels.KernelFilePathLength, o[1]);
        Assert.Equal("1 + 2".Length + 3, o[2]);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Kernel_NullStringOrIndexOutsideIt_ThrowsAsCSharpDoes()
    {
        Assert.Throws<NullReferenceException>(() => Run(5));
        Assert.Throws<IndexOutOfRangeException>(() => Run(8));
        var nullElement = Assert.Throws<NullReferenceException>(() => Run(13));
        Assert.DoesNotContain("outside", nullElement.Message, StringComparison.Ordinal);
    }

    private static int[] Run(int mode)
    {
        var o = new int[StringParameterDifferentialKernels.Columns];
        StringParameterDifferentialKernels.LaunchStringKernel([mode], o);
        return o;
    }
}
