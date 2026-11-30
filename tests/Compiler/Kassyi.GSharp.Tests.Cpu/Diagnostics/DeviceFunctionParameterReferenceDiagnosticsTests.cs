using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A device function parameter that holds a reference to a managed object has no device representation (GSH0112), as a
/// kernel parameter of the same type has: a class or an interface such as <c>IEnumerable&lt;T&gt;</c>. The cases are
/// the device functions of existing test case files; <c>object</c> stays GSH0003 alone (see
/// <see cref="KernelMethodGroupDiagnosticsTests"/>).
/// </summary>
[Category(TestCategory.Compiler)]
public class DeviceFunctionParameterReferenceDiagnosticsTests
{
    private const string InterfaceCase = "Analyzers/IteratorConsumption_SadPath.cs";
    private const string ClassCase = "Diagnostics/WithExpressionUnsupported.cu.cs";

    // Sink(IEnumerable<int> items) at line 19 and ClassRecord(WithRecordClass source) at line 42: once, at the parameter
    [Theory]
    [InlineData("Cpu", InterfaceCase, 19, 29, 19, 51)]
    [InlineData("Cuda", InterfaceCase, 19, 29, 19, 51)]
    [InlineData("Cpu", ClassCase, 42, 35, 42, 57)]
    [InlineData("Cuda", ClassCase, 42, 35, 42, 57)]
    [Scenario(TestScenario.SadPath)]
    public async Task DeviceFunctionParameter_ReferenceToManagedObject_ReportsGsh0112AtTheParameter(
        string dialect, string testCase, int startLine, int startColumn, int endLine, int endColumn)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(testCase, dialect);

        Assert.Equal(
            [(Analyzer, startLine, startColumn, endLine, endColumn)],
            diagnostics.Ranges(GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DeviceFunctionParameter_ReferenceToManagedObject_NamesTheDeviceFunction(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(InterfaceCase, dialect);

        var message = Assert.Single(
            diagnostics,
            static d => d.Id == GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id).Message;
        Assert.Equal(
            "Parameter 'items' of device function 'IteratorConsumptionSadPathKernels.Sink' has the type 'IEnumerable<int>', " +
            "which holds references to managed objects and has no device representation. Pass the values the code " +
            "reads, or structs, instead.",
            message);
    }

    // Without the analyzers, as in the projects under tests/ (#463), the generator states the parameter it cannot write
    // in the native source with its place in the user's file, and writes no undefined C++ type name
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DeviceFunctionParameter_ReferenceToManagedObject_GeneratedSourceStatesGsh0112(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(ClassCase));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.Equal(
            ["(42,35): GSH0112"],
            KernelDiagnostics.FindStatedFailures(run)
                .Where(static f => f.Failure.EndsWith(GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id))
                .Select(static f => f.Failure[f.Failure.IndexOf('(', StringComparison.Ordinal)..])
                .Order());
    }
}
