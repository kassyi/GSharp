using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// The device holds a string as a view of constant UTF-16 code units, so a string argument that is a concatenation, a
/// call result or an interpolation of a variable has no value there (GSH0002, at the argument), while a constant, a
/// constant interpolation, <c>nameof</c> and a <c>?:</c> of constants are fine. A string parameter of a device function
/// is no longer GSH0112.
/// </summary>
[Category(TestCategory.Compiler)]
public class DeviceStringValueDiagnosticsTests
{
    private const string TestCase = "Diagnostics/DeviceStringValueUnsupported.cu.cs";

    // "n" + x (line 18), x.ToString() (19), $"{x}" (20) and the branch "b" + x (24), once each at the argument; the
    // constant interpolation (21), nameof (22) and the conditional of constants (23) are not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StringArgument_ValueTheDeviceCannotMake_ReportsGsh0002AtTheArgument(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 18, 21, 18, 28),
                (Analyzer, 19, 21, 19, 33),
                (Analyzer, 20, 21, 20, 27),
                (Analyzer, 24, 21, 24, 42)
            ],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id));
    }

    // Without the analyzers, as in the projects under tests/ (#463), the generator states each argument in the native
    // source and writes no C++ for it: no pointer arithmetic on the literal
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StringArgument_ValueTheDeviceCannotMake_GeneratedSourceStatesGsh0002(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.Equal(
            ["(18,21): GSH0002", "(19,21): GSH0002", "(20,21): GSH0002", "(24,21): GSH0002"],
            KernelDiagnostics.FindStatedFailures(run)
                .Where(static f => f.Failure.EndsWith(GSharpDiagnostics.StringNotSupported.Id))
                .Select(static f => f.Failure[f.Failure.IndexOf('(', StringComparison.Ordinal)..])
                .Order());
    }
}
