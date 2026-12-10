using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// An indexer of a struct is a call of its accessor function. The uses that G# does not write are GSH0003 at the use:
/// a write other than a simple assignment statement, an indexer that returns a reference or has a <c>params</c>
/// parameter, one with a parameter or a result of a reference type or of a type the device has no representation for, and an assignment whose arguments and value
/// interfere.
/// </summary>
[Category(TestCategory.Compiler)]
public class StructIndexerDiagnosticsTests
{
    private const string Case = "Analyzers/StructIndexerUnsupported.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnsupportedUses_StructIndexer_ReportGsh0003AtTheUse(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Case, dialect);

        Assert.Equal(
            [
                (Analyzer, 34, 9, 34, 21),
                (Analyzer, 35, 9, 35, 16),
                (Analyzer, 36, 23, 36, 34),
                (Analyzer, 37, 21, 37, 31),
                (Analyzer, 38, 21, 38, 34),
                (Analyzer, 40, 9, 40, 22),
                (Analyzer, 56, 21, 56, 31),
                (Analyzer, 57, 21, 57, 29),
                (Analyzer, 70, 21, 70, 57),
                (Analyzer, 71, 26, 71, 40),
            ],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
    }
}
