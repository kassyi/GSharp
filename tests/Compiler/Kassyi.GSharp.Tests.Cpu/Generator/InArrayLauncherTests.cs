namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// Verifies how the launchers take the array parameters of a kernel, by compiling calls that pass them the wrong way:
/// an <c>in</c> or <c>ref readonly</c> array by value in both launchers (so a caller cannot pass it the variable of an
/// assigned <c>ref</c> array, CS1615 for <c>in x</c>), a <c>ref</c> array that the kernel never assigns by value in
/// the pointer launcher (CS1615 for <c>ref p</c>), and one that the kernel assigns by reference there (CS1620).
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class InArrayLauncherTests
{
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Launch_ArrayArgumentPassedAgainstTheLauncherForm_IsReportedPerCall(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(Path.Combine("Generator", "InArrayLauncherCalls.cs"));

        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, dialect);

        // Only the errors of the test case's own tree; the generated launchers must build
        var callerTree = output.SyntaxTrees.First();
        var errors = output.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => (d.Id, ReferenceEquals(d.Location.SourceTree, callerTree),
                d.Location.GetLineSpan().StartLinePosition.Line + 1))
            .ToArray();
        Assert.Equal(
            [
                ("CS1615", true, 36), ("CS1615", true, 37), ("CS1615", true, 38), ("CS1615", true, 39),
                ("CS1615", true, 41), ("CS1620", true, 43)
            ],
            errors);
    }
}
