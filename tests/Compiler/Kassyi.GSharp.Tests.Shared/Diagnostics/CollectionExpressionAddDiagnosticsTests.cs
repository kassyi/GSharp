using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A collection expression whose target is a struct with <c>Add</c> calls the <c>Add</c> of each element, so an
/// <c>Add</c> that G# cannot call reports what a written call of the same method reports, at the element (#1984).
/// </summary>
[Category(TestCategory.Compiler)]
public class CollectionExpressionAddDiagnosticsTests
{
    private const string TestCase = "Diagnostics/CollectionExpressionAddUnsupported.cs";

    // Line 73: two elements of an instance Add without [GpuDeviceFunction]
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnmarkedAdd_ExpressionElement_ReportsGsh0107AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 73, 37, 73, 46), (Analyzer, 73, 48, 73, 49)],
            diagnostics.Ranges(GSharpDiagnostics.UnmarkedMethodCalledFromGpuCode.Id));
    }

    // Line 80: a generic Add has no instantiation for an element
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericAdd_ExpressionElement_ReportsGsh0003AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 80, 35, 80, 44), (Analyzer, 80, 46, 80, 49)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "a collection expression element whose Add is a generic method"));
    }

    // Line 87: an Add that reaches a barrier has no call form outside a written call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierAdd_ExpressionElement_ReportsGsh0003AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 87, 35, 87, 44)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "a collection expression element whose Add reaches a barrier"));
    }

    // Line 94: an Add that takes params
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ParamsAdd_ExpressionElement_ReportsGsh0003AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 94, 30, 94, 39)],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "a collection expression element whose Add takes params"));
    }

    // Line 102: a spread over a sequence that is not an array, a Span or a ReadOnlySpan; line 109: a with element
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SpreadOverIteratorAndWithElement_ReportsGsh0003AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 102, 33, 102, 41)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "a spread element over a source other than"));
        Assert.Equal(
            [(Analyzer, 109, 33, 109, 39)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "a with element in a collection expression"));
    }

    // Line 117: C# evaluates the first element and calls its Add before the shuffle in the second one; the CPU paths
    // would run the shuffle first. Line 118: the shuffle is the first value C# evaluates after the creation
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SplitInSecondElement_ReportsGsh0062AtTheCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 117, 36, 117, 47)],
            diagnostics.Ranges(GSharpDiagnostics.SuspendingCallInUnsupportedContext.Id));
    }

    // Line 126: C# converts each int to int? for Add, a conversion that has no form here
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SpreadItemsConvertedToNullable_ReportsGsh0003AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 126, 36, 126, 44)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "items need a conversion to the parameter type"));
    }

    // The generator states each failure as #error at the place where the analyzer reports it
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnsupportedAdd_GeneratorStatesTheFailure_AnalyzerReportsItAtTheSamePlace(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(TestCase);
        var run = await KernelDiagnostics.RunCompilationAsync(RoslynTestUtility.CreateCompilation(source), dialect);

        var failures = KernelDiagnostics.FindStatedFailures(run);

        Assert.NotEmpty(failures);
        Assert.All(failures, static failure => Assert.True(failure.IsReported, failure.Failure));
    }
}
