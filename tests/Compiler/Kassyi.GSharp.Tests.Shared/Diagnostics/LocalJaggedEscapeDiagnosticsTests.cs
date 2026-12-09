#nullable enable
namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// An array of arrays that device code builds lives in the C++ stack of the function that builds it, so it cannot be
/// returned, and its length must be a constant: both are diagnosed instead of leaving a dangling or unsized array.
/// </summary>
[Category(TestCategory.Compiler)]
public class LocalJaggedEscapeDiagnosticsTests
{
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LocalJagged_ReturnedOrNonConstantRows_IsDiagnosed(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/LocalJaggedEscape.cs", dialect);

        var reported = diagnostics
            .Where(static d => d.Origin == DiagnosticOrigin.Analyzer &&
                               d.Id is "GSH0004" or "GSH0091" or "GSH0003" or "GSH0001")
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .ToList();
        Assert.Equal(
            [
                ("GSH0004", 8, 27, 8, 31),
                ("GSH0091", 8, 82, 8, 83),
                ("GSH0003", 14, 92, 14, 93),
                ("GSH0001", 17, 62, 17, 74),
                ("GSH0091", 23, 118, 23, 131)
            ],
            reported);
    }
}
