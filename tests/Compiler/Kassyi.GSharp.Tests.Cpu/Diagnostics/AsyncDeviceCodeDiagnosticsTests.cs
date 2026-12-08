using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// An async kernel or device function, or an async local function or lambda in one, is reported once at its name (at the
/// <c>async</c> keyword of a lambda) by the analyzer in both dialects; the generator states each place as <c>#error</c>.
/// The expected ranges are (start line, start column, end line, end column) in <c>Generator/Cases/AsyncDeviceCodeCases.cs</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class AsyncDeviceCodeDiagnosticsTests
{
    private const string TestCase = "Generator/Cases/AsyncDeviceCodeCases.cs";

    private static string ReadCases() =>
        File.ReadAllText(RepositoryPaths.Combine("tests", "Compiler", "Kassyi.GSharp.Tests.Cpu", "Generator", "Cases",
            "AsyncDeviceCodeCases.cs"));

    // Every form in the file that G# leaves out, in order: a method at its name, a local function at its name and a
    // lambda at its async keyword (a function that suspends and awaits has one more, at its await: the scan of a suspending
    // function reports it as it did before). Nothing for the pragma forms (the analyzer's diagnostic is hidden), the host
    // method and its lambda, and the kernels that only call
    private static readonly (DiagnosticOrigin, int, int, int, int)[] s_expected =
    [
        (Analyzer, 86, 39, 86, 59),
        (Analyzer, 92, 41, 92, 56),
        (Analyzer, 98, 42, 98, 55),
        (Analyzer, 104, 42, 104, 65),
        (Analyzer, 111, 39, 111, 57),
        (Analyzer, 118, 39, 118, 54),
        (Analyzer, 124, 39, 124, 56),
        (Analyzer, 130, 34, 130, 61),
        (Analyzer, 136, 34, 136, 51),
        (Analyzer, 146, 29, 146, 34),
        (Analyzer, 156, 21, 156, 26),
        (Analyzer, 163, 39, 163, 50),
        (Analyzer, 167, 39, 167, 52),
        (Analyzer, 180, 50, 180, 75),
        (Analyzer, 188, 50, 188, 70),
        (Analyzer, 195, 39, 195, 55),
        (Analyzer, 201, 42, 201, 55),
        (Analyzer, 235, 49, 235, 69),
        (Analyzer, 247, 42, 247, 65),
        (Analyzer, 247, 102, 247, 128),
        (Analyzer, 254, 42, 254, 60),
    ];

    private static void AssertValidCSharp()
    {
        var source = ReadCases();
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    // The empty-builder form of the issue, the value-returning builder, async void, local functions, lambdas, async
    // kernels, partial methods and the forms that suspend all give one GSH0046 at their own place, whether or not the
    // function suspends (the validator of suspending functions reports none of its own any more)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncForms_EachPlace_ReportsGsh0046OnceAtItsName(string dialect)
    {
        AssertValidCSharp();

        var diagnostics = await KernelDiagnostics.RunAsync(ReadCases(), dialect);

        Assert.Equal(s_expected, diagnostics.Ranges(GSharpDiagnostics.AsyncYieldInKernelProhibited.Id));
    }

    // What the transpiler finds in the body is still reported besides GSH0046: the await using of an async function is
    // GSH0003 at the statement, and the function is GSH0046 at its name (the analyzer does not stop at the failure)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AwaitUsingFunction_Async_ReportsGsh0046AtTheNameAndGsh0003AtTheStatement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(ReadCases(), dialect);

        Assert.Equal(
            [(Analyzer, 254, 42, 254, 60)],
            diagnostics.Ranges(GSharpDiagnostics.AsyncYieldInKernelProhibited.Id)
                .Where(static r => r.StartLine == 254)
                .ToList());
        Assert.Equal(
            [(Analyzer, 256, 13, 256, 66)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'await using'"));
    }

    // A pragma hides the diagnostic, not the failure: the generator still states GSH0046 as #error for the function
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task Pragma_DisablingGsh0046_KeepsTheStatedFailure(string dialect)
    {
        var source = ReadCases();
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.DoesNotContain(run.Analyzer, static d => d.Id == GSharpDiagnostics.AsyncYieldInKernelProhibited.Id &&
                                                        d.Location.GetLineSpan().StartLinePosition.Line is 208 or 212);

        var failures = KernelDiagnostics.FindStatedFailures(run)
            .Where(static f => f.Failure.EndsWith("GSH0046", StringComparison.Ordinal))
            .ToList();
        Assert.Contains(failures, static f => f.Failure.Contains("(209,39)", StringComparison.Ordinal) && !f.IsReported);
        Assert.Contains(failures, static f => f.Failure.Contains("(213,39)", StringComparison.Ordinal) && !f.IsReported);
    }

    // A failure that the generator states is one that the analyzer reports, except behind a pragma
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task StatedFailures_AreReportedByTheAnalyzer_ExceptBehindAPragma(string dialect)
    {
        var source = ReadCases();
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        var unreported = KernelDiagnostics.FindStatedFailures(run)
            .Where(static f => f.Failure.EndsWith("GSH0046", StringComparison.Ordinal) && !f.IsReported)
            .Select(static f => f.Failure.Substring(f.Failure.LastIndexOf('(')).Split(':')[0])
            .Order()
            .ToList();

        Assert.Equal(["(209,39)", "(213,39)"], unreported);
    }
}
