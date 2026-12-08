#nullable enable
namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// The indexer of <c>Vector2</c>, <c>Vector3</c> and <c>Vector4</c> has no C++ subscript on the device: the access is
/// GSH0109, naming the accessor, and no subscript reaches the generated C++.
/// </summary>
[Category(TestCategory.Compiler)]
public class VectorIndexerDiagnosticsTests
{
    private const string TestCase = "Diagnostics/VectorIndexer.cs";

    [Theory]
    [InlineData("Cpu", "StandardCppDialect")]
    [InlineData("Cuda", "GSharpCudaDialect")]
    [Scenario(TestScenario.SadPath)]
    public async Task VectorIndexer_ReadAndWrite_ReportsGsh0109AtTheAccess(string dialect, string dialectName)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        var reported = diagnostics
            .Where(static d => d.Id == GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id && d.Origin == DiagnosticOrigin.Analyzer)
            .Select(static d => (d.StartLine, d.StartColumn, d.EndLine, d.EndColumn, d.Message))
            .ToList();
        Assert.Equal(
            [
                (12, 16, 12, 23, Gsh0109("Vector3.this[int].get", dialectName)),
                (20, 9, 20, 13, Gsh0109("Vector3.this[int].set", dialectName)),
                (28, 16, 28, 23, Gsh0109("Vector2.this[int].get", dialectName)),
                (28, 26, 28, 33, Gsh0109("Vector4.this[int].get", dialectName))
            ],
            reported);
    }

    private static string Gsh0109(string accessor, string dialectName) =>
        $"The method '{accessor}' has no implementation in the '{dialectName}' dialect and cannot be called from GPU code";
}
