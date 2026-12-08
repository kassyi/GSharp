using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A constant pattern that the device has no comparison for is one GSH0003 at the pattern, with the same text for
/// <c>x is K</c> (a null constant on a string, a constant against a <c>Nullable&lt;decimal&gt;</c>); the arm of a switch
/// expression over a <c>decimal?</c> is stopped at its decimal constant.
/// </summary>
[Category(TestCategory.Compiler)]
public class ConstantPatternDiagnosticsTests
{
    private const string TestCase = "Diagnostics/ConstantPatternUnsupported.cu.cs";

    private const string Message =
        "constant pattern on a value that is not a primitive, an enum or a string, or a null constant on a string";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ConstantPattern_InputWithoutAComparison_ReportsGsh0003AtThePattern(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // The null constant on a string and the constant against a decimal? in an is test
        Assert.Equal(
            [(Analyzer, 14, 16, 14, 31), (Analyzer, 23, 19, 23, 32)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, Message));

        // The arm of a switch expression over a decimal? is stopped at its decimal constant, before a pattern test is
        // planned, so no wrong comparison is written for it
        Assert.Contains((Analyzer, 33, 13, 33, 15), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "decimal"));
    }
}
