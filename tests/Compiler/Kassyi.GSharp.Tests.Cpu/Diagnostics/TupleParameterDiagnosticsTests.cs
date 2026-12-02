using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A tuple kernel parameter crosses to the device as <c>System_ValueTuple</c> of its elements; one whose element is a
/// reference type (a string) has no device form and is reported once, as GSH0112 at the parameter, and by no other rule.
/// </summary>
[Category(TestCategory.Compiler)]
public class TupleParameterDiagnosticsTests
{
    private const string TestCase = "Diagnostics/TupleParameterManagedElement.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TupleParameter_StringElement_ReportsGsh0112Once(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id],
            diagnostics.Where(static d => d.Id.StartsWith("GSH", StringComparison.Ordinal)).Select(static d => d.Id)
                .Distinct());
        Assert.Single(diagnostics.Ranges(GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task StructField_TupleOfDeviceTypes_ReportsNoLayoutDiagnostic(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.FieldTypeHasNoDeviceRepresentation.Id));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.StructLayoutNotRepresentable.Id));
    }
}
