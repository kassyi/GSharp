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
            .Where(static d => d.Id == GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id &&
                               d.Origin == DiagnosticOrigin.Analyzer)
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

    // The generator states the same failure as an #error at the access, so no C++ subscript of a vector reaches the
    // build
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task VectorIndexer_ReadAndWrite_GeneratorStatesTheFailureAtTheAccess(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        var stated = KernelDiagnostics.FindStatedFailures(run)
            .Where(static f => f.Failure.EndsWith("GSH0109", StringComparison.Ordinal))
            .Select(static f => f.Failure)
            .ToList();

        Assert.Equal(
            ["(12,16): GSH0109", "(20,9): GSH0109", "(28,16): GSH0109", "(28,26): GSH0109"],
            stated);
    }

    // A call that C# removes does not run, so its arguments are not checked
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task VectorIndexer_InARemovedCall_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/VectorIndexerRemovedCall.cs", dialect);

        Assert.Empty(diagnostics.Where(static d => d.Id == GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id));
    }

    // The call C# removes is gone from the analyzer result, from the failures the generator states, and from the
    // generated sources: no subscript of the vector reaches the build
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task VectorIndexer_InARemovedCall_LeavesNoSubscriptInTheGeneratedSource(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Diagnostics/VectorIndexerRemovedCall.cs"));
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        var generated = string.Concat(run.Output.SyntaxTrees
            .Where(tree => !run.Input.SyntaxTrees.Contains(tree))
            .Select(static tree => tree.ToString()));
        Assert.Empty(KernelDiagnostics.FindStatedFailures(run));
        // Only the read of the component remains: the removed call leaves no access of the vector array behind
        var accesses = generated.AsSpan().Count("__gsharp_array_at(__gsharp_id_0_v");
        Assert.Equal(1, accesses);
    }

    private static string Gsh0109(string accessor, string dialectName) =>
        $"The method '{accessor}' has no implementation in the '{dialectName}' dialect and cannot be called from GPU " +
        "code";
}
