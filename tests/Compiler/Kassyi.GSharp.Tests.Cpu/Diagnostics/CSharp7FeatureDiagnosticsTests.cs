using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// C# 7.0 to 7.3 forms that device code reports instead of building: each is reported once, at the construct, by the
/// analyzer in both dialects. The expected ranges are (start line, start column, end line, end column) in
/// <c>CSharp7Forms.cs</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class CSharp7FeatureDiagnosticsTests
{
    private const string TestCase = "Diagnostics/LanguageFeatures/CSharp7Forms.cs";

    // The forms are legal C#; only the compiler of G# rejects them
    private static void AssertValidCSharp()
    {
        var source = RoslynTestUtility.ReadTestCase(TestCase);
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    // is with a constant written as a literal, C# 7.0: GSH0003 at the is expression; is var is reported the same way
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task IsPattern_LiteralConstantAndVarPattern_ReportsGsh0003AtTheIsExpression(string dialect)
    {
        AssertValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 15, 20, 15, 26), (Analyzer, 16, 21, 16, 29), (Analyzer, 23, 20, 23, 33)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'IsPatternExpression'"));
    }

    // A switch statement with pattern labels, C# 7.0: GSH0003 at each label that is not a constant
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SwitchStatement_PatternLabelsWithWhen_ReportsGsh0003AtEachLabel(string dialect)
    {
        AssertValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 32, 17, 32, 40), (Analyzer, 35, 17, 35, 35)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'CasePatternSwitchLabel'"));
    }

    // case null on a Nullable<int>: the label cannot name a C++ case label
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SwitchStatement_CaseNullOnANullableInt_ReportsGsh0003AtTheLabelValue(string dialect)
    {
        AssertValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 51, 22, 51, 26)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "case value that is not an integer"));
    }

    // Gpu.SyncThreads() in a local function: the CPU dialects resume a kernel only in the statements of its body
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LocalFunction_SyncThreadsInsideIt_ReportsGsh0037AtTheCall(string dialect)
    {
        AssertValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 67, 17, 67, 34)],
            diagnostics.Ranges(GSharpDiagnostics.DivergentBarrierProhibited.Id, "'SyncThreads' cannot be called in a lambda or local function"));
    }

    // A params array on a local function: GSH0034 at the parameter, as for a method
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LocalFunction_ParamsArray_ReportsGsh0034AtTheParameter(string dialect)
    {
        AssertValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 79, 23, 79, 42)],
            diagnostics.Ranges(GSharpDiagnostics.ParamsModifierNotSupported.Id, "'values'"));
    }

    // async ValueTask<int>, C# 7.0: GSH0004 at the method name (the result type is not void or blittable) and Task.Yield() has no implementation (GSH0109)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncDeviceFunction_ValueTaskResult_ReportsGsh0004AndGsh0109(string dialect)
    {
        AssertValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 85, 44, 85, 63)],
            diagnostics.Ranges(GSharpDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "'System.Threading.Tasks.ValueTask<int>'"));
        Assert.Equal(
            [(Analyzer, 87, 19, 87, 31)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'Task.Yield()'"));
    }

    // The same function is async, so GSH0046 is reported at its name as well, where GSH0004 is
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncDeviceFunction_ValueTaskResult_AlsoReportsGsh0046AtTheName(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 85, 44, 85, 63)],
            diagnostics.Ranges(GSharpDiagnostics.AsyncYieldInKernelProhibited.Id));
    }
}
