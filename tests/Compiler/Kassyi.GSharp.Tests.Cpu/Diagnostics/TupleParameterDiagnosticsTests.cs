using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A tuple kernel parameter crosses to the device as <c>System_ValueTuple</c> of its elements; one whose element is a
/// reference type (a string), also in a nested tuple, has no device form and is reported once, as GSH0112 at the
/// parameter, and by no other rule. A struct field of a tuple of device types gets no diagnostic.
/// </summary>
[Category(TestCategory.Compiler)]
public class TupleParameterDiagnosticsTests
{
    private const string TestCase = "Diagnostics/TupleParameterManagedElement.cu.cs";

    // HolderKernel and TupleFieldHolder, lines 22 to 33 of the case
    private const int HolderFirstLine = 22;
    private const int HolderLastLine = 33;

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TupleParameter_StringElementDirectOrNested_ReportsGsh0112OncePerParameter(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id],
            diagnostics.Where(static d => d.Id.StartsWith("GSH", StringComparison.Ordinal)).Select(static d => d.Id)
                .Distinct());
        Assert.Equal(
            [11, 17],
            diagnostics.Ranges(GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id)
                .Select(static range => range.StartLine));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task StructField_TupleOfDeviceTypes_ReportsNoDiagnostic(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Empty(diagnostics.Where(static d =>
            d.Id.StartsWith("GSH", StringComparison.Ordinal) &&
            d.StartLine is >= HolderFirstLine and <= HolderLastLine));
    }

    // TupleParameterLongKernels, from line 35 to the end of the case
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task LongTuple_RestOfOneElement_ReportsNoDiagnostic(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Empty(diagnostics.Where(static d =>
            d.Id.StartsWith("GSH", StringComparison.Ordinal) && d.StartLine >= 35));
    }
}
