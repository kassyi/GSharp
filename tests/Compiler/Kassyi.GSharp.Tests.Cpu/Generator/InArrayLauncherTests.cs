namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// Verifies that the launchers take an <c>in</c> or <c>ref readonly</c> array kernel parameter by value, so that a
/// caller cannot pass it the variable of an assigned <c>ref</c> array parameter: C# then rejects <c>in x</c> (CS1615).
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class InArrayLauncherTests
{
    // The source calls the launchers with "in x", which compiles only when the launcher takes k by reference
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void Launch_InArgumentForAnInOrRefReadOnlyArray_IsCS1615(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(Path.Combine("Generator", "InArrayLauncherCalls.cs"));

        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, dialect);

        var errors = output.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => (d.Id, d.Location.GetLineSpan().StartLinePosition.Line + 1))
            .ToArray();
        Assert.Equal([("CS1615", 28), ("CS1615", 29)], errors);
    }
}
