using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A delegate form that device code cannot represent is reported (GSH0003) at the form, on every dialect: the build of the
/// generated code would otherwise fail without a diagnostic of G#.
/// </summary>
[Category(TestCategory.Compiler)]
public class DelegateRepresentationDiagnosticsTests
{
    private const string ClassTypeArgumentTestCase = "Diagnostics/DelegateClassTypeArgument.cu.cs";

    // Line 19 is a device function parameter, lines 24 and 25 locals; line 26 has an array and a string, which are
    // device types
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateType_ClassTypeArgument_ReportsGsh0003AtTheClass(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(ClassTypeArgumentTestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 19, 39, 19, 59),
                (Analyzer, 24, 14, 24, 34),
                (Analyzer, 25, 19, 25, 36)
            ],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "class type in a delegate type"));
    }
}
