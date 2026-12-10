using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A delegate form that device code cannot represent is reported (GSH0003) at the form, on every dialect: the build of the
/// generated code would otherwise fail without a diagnostic of G#.
/// </summary>
[Category(TestCategory.Compiler)]
public class DelegateRepresentationDiagnosticsTests
{
    private const string ClassTypeArgumentTestCase = "Diagnostics/DelegateClassTypeArgument.cu.cs";
    private const string RepresentationTestCase = "Diagnostics/DelegateRepresentation.cu.cs";
    private const string AcceptedTestCase = "Diagnostics/DelegateRepresentationAccepted.cu.cs";

    // Line 19 is a device function parameter, lines 24 and 25 locals; line 26 has an array and a string, which are
    // device types
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateType_ClassTypeArgument_ReportsGsh0003AtTheClass(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(ClassTypeArgumentTestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 19, 39, 19, 59),
                (Analyzer, 24, 14, 24, 34),
                (Analyzer, 25, 19, 25, 36)
            ],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "class type in a delegate type"));
    }

    // Line 23 is an array of delegates
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ArrayOfDelegates_Declared_ReportsGsh0003AtTheType(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(RepresentationTestCase, dialect);

        Assert.Equal(
            [(Analyzer, 23, 9, 23, 25)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "array of delegates"));
    }

    // Line 31 assigns a second lambda to a closure, line 35 merges two lambdas with ?:, line 36 merges with ??. Line 33
    // assigns a static method to a variable that holds one and line 34 merges two static methods: a function pointer
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateVariable_ClosureReassignedOrMerged_ReportsGsh0003AtTheExpression(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(RepresentationTestCase, dialect);

        Assert.Equal(
            [
                (Analyzer, 31, 9, 31, 29),
                (Analyzer, 35, 32, 35, 60),
                (Analyzer, 36, 36, 36, 51)
            ],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "delegate variable that takes more than one"));
    }

    // Line 37 declares a delegate local without an initial value; the assignment on line 38 is not reported again
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateLocal_WithoutInitialValue_ReportsGsh0003AtTheVariable(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(RepresentationTestCase, dialect);

        Assert.Equal(
            [(Analyzer, 37, 24, 37, 38)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "delegate variable without an initial value"));
    }

    // Line 18 takes a delegate by ref; the assignment to it in the same line is not reported again
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateParameter_ByRef_ReportsGsh0003AtTheType(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(RepresentationTestCase, dialect);

        Assert.Equal(
            [(Analyzer, 18, 35, 18, 49)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "ref or out delegate parameter"));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "delegate variable that takes more than one")
            .Where(static r => r.StartLine == 18));
    }

    // The forms next to the reported ones: lambdas and method groups held once, static methods reassigned, merged and
    // created, a delegate passed to a device function, a delegate compared with null
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task DelegateForms_ThatTheDeviceRepresents_ReportNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(AcceptedTestCase, dialect);

        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "delegate"));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "array of"));
    }
}
