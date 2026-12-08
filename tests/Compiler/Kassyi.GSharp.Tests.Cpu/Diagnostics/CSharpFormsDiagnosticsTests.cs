using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// C# forms that the device cannot run are reported once, at the construct, as GSH0003 and never as a C++ build
/// error: an <c>extern</c> local function (it has no body) and a store through the pointer of <c>fixed</c> over a
/// string (it would change the interned string, which the device holds as a read-only constant).
/// </summary>
[Category(TestCategory.Compiler)]
public class CSharpFormsDiagnosticsTests
{
    private const string TestCase = "Diagnostics/CSharpFormsUnsupported.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LocalFunction_Extern_ReportsGsh0003AtTheModifier(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 15, 16, 15, 22)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "extern local function"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Fixed_StoreThroughTheStringPointer_ReportsGsh0003AtTheStore(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 25, 13, 25, 21)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "write through the pointer of a fixed statement"));
    }
}
