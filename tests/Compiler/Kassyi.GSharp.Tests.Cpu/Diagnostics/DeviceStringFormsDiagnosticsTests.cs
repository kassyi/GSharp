using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A string parameter is a read-only view of code units, so assigning it (<c>=</c>, <c>??=</c>), taking it by
/// <c>ref</c>, <c>out</c> or <c>in</c>, matching it with a constant pattern and switching on it are GSH0003, and the
/// argument of <c>string.IsNullOrEmpty</c> or of a null test that the device cannot make is GSH0002, both from the
/// analyzer and, without analyzers, from the generator at the same place.
/// </summary>
[Category(TestCategory.Compiler)]
public class DeviceStringFormsDiagnosticsTests
{
    private const string TestCase = "Diagnostics/DeviceStringFormsUnsupported.cu.cs";

    // text = "a" (15), text ??= "x" (22), out string (27), the assignment in the out function (29), text is "abc" (33),
    // switch (text) (40), text switch { ... } (48)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StringParameter_UnsupportedForms_ReportsGsh0003AtTheForm(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 15, 9, 15, 19),
                (Analyzer, 22, 9, 22, 21),
                (Analyzer, 27, 37, 27, 52),
                (Analyzer, 29, 9, 29, 19),
                (Analyzer, 33, 55, 33, 68),
                (Analyzer, 40, 18, 40, 21),
                (Analyzer, 48, 56, 48, 88)
            ],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
    }

    // string.IsNullOrEmpty("n" + x) (51) and ("n" + x) is null (54): the concatenation, once each, and no report for
    // the supported IsNullOrEmpty call itself
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NullTestOrIsNullOrEmpty_ValueTheDeviceCannotMake_ReportsGsh0002AtTheValue(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 51, 81, 51, 88), (Analyzer, 54, 57, 54, 66)],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id));
    }

    // Without the analyzers, as in the projects under tests/ (#463), the generator states each form at the same place
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StringForms_GeneratedSource_StatesTheSameFailuresAsTheAnalyzer(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        var stated = KernelDiagnostics.FindStatedFailures(run);
        Assert.Equal(
            [
                "(15,9): GSH0003", "(22,9): GSH0003", "(27,37): GSH0003", "(29,9): GSH0003", "(33,55): GSH0003",
                "(40,18): GSH0003", "(48,56): GSH0003", "(51,81): GSH0002", "(54,57): GSH0002"
            ],
            stated.Select(static f => f.Failure[f.Failure.LastIndexOf('(')..]).Order());
        Assert.All(stated, static f => Assert.True(f.IsReported, f.Failure));
    }
}
