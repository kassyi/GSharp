using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// The delegate forms that the device cannot represent are reported (GSH0003) at the form, on every dialect, each form
/// with the span asserted. The cases are the forms that the build of the generated code would otherwise reject without
/// a diagnostic of G#.
/// </summary>
[Category(TestCategory.Compiler)]
public class DelegateRepresentationFormsDiagnosticsTests
{
    private const string FormsTestCase = "Diagnostics/DelegateRepresentationForms.cu.cs";
    private const string NeighbourFormsTestCase = "Diagnostics/DelegateRepresentationNeighbourForms.cu.cs";

    private static async Task<IReadOnlyList<(DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn)>>
        NeighbourRangesAsync(string dialect, string message)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(NeighbourFormsTestCase, dialect);
        return [.. diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, message).OrderBy(static r => r.StartLine)];
    }

    // Line 31 declares a delegate without an initial value in a for statement; the assignment on line 33 is not reported
    // again, and line 38 (an initial value, a static method assigned) is not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateLocal_OfAForStatementWithoutInitialValue_ReportsGsh0003(string dialect)
    {
        Assert.Equal(
            [(Analyzer, 31, 29, 31, 30)],
            await NeighbourRangesAsync(dialect, "delegate variable without an initial value"));
        Assert.Empty(await NeighbourRangesAsync(dialect, "delegate variable that takes more than one"));
    }

    // Lines 23 and 26 take a Span and a ReadOnlySpan of delegates as a parameter
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SpanOfDelegates_AsAParameter_ReportsGsh0003(string dialect)
    {
        Assert.Equal(
            [
                (Analyzer, 23, 30, 23, 50),
                (Analyzer, 26, 38, 26, 66)
            ],
            await NeighbourRangesAsync(dialect, "array of delegates"));
    }

    // Line 47 returns the Invoke method group of a cast lambda and line 48 that of a local that holds a lambda; lines 50
    // and 51 return a copy of a closure made outside the lambda (directly and through Invoke), which is not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Lambda_ReturningTheInvokeGroupOfItsClosure_ReportsGsh0003ButNotACopyOfAnOuterOne(string dialect)
    {
        Assert.Equal(
            [
                (Analyzer, 47, 47, 47, 89),
                (Analyzer, 48, 52, 48, 116)
            ],
            await NeighbourRangesAsync(dialect, "lambda that returns a lambda"));
    }

    // Line 58 casts to an alias of a delegate type with a class, line 59 to a delegate type of the user with a class and
    // line 60 to the same type by a qualified name, line 61 takes default of the alias; line 62 declares a local of the
    // alias, reported at its type once
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateType_NamedByAnAliasOrItsNameOutsideADeclaration_ReportsGsh0003(string dialect)
    {
        Assert.Equal(
            [
                (Analyzer, 58, 20, 58, 33),
                (Analyzer, 59, 20, 59, 44),
                (Analyzer, 60, 20, 60, 56),
                (Analyzer, 61, 26, 61, 39),
                (Analyzer, 62, 9, 62, 22)
            ],
            await NeighbourRangesAsync(dialect, "class type in a delegate type"));
    }

    private static async Task<IReadOnlyList<(DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn)>>
        RangesAsync(string dialect, string message)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(FormsTestCase, dialect);
        return [.. diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, message).OrderBy(static r => r.StartLine)];
    }

    // Line 44 assigns with ??=, line 51 merges a lambda and a method with a switch expression (the switch of line 52 has
    // two static methods), line 79 assigns a static method to a variable that holds a lambda, line 106 assigns a local
    // function to a variable that holds another, line 108 merges a method with a lambda, line 129 assigns an instance
    // method to a variable that holds a static one
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateVariable_CoalescedSwitchedOrAssignedFromLocalFunctions_ReportsGsh0003(string dialect)
    {
        var ranges = await RangesAsync(dialect, "delegate variable that takes more than one");

        Assert.Equal(
            [
                (Analyzer, 44, 9, 44, 21),
                (Analyzer, 51, 32, 51, 69),
                (Analyzer, 79, 9, 79, 23),
                (Analyzer, 106, 9, 106, 27),
                (Analyzer, 108, 32, 108, 57),
                (Analyzer, 129, 9, 129, 25)
            ],
            ranges);
    }

    // Line 32 is a parameter, line 59 an array creation, line 60 an implicit one and line 61 a collection expression; lines
    // 178 and 179 declare a Span and a ReadOnlySpan of delegates, whose initializers are not reported again
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ArrayOfDelegates_OutsideADeclaration_ReportsGsh0003(string dialect)
    {
        var ranges = await RangesAsync(dialect, "array of delegates");

        Assert.Equal(
            [
                (Analyzer, 32, 28, 32, 44),
                (Analyzer, 59, 26, 59, 42),
                (Analyzer, 60, 22, 60, 46),
                (Analyzer, 61, 22, 61, 38),
                (Analyzer, 178, 9, 178, 29),
                (Analyzer, 179, 9, 179, 37)
            ],
            ranges);
    }

    // Line 67 is a delegate type of its own with a class parameter, line 68 an array of a class, line 69 an interface,
    // line 70 the natural type of a lambda, line 137 a record class as a type argument and line 171 a generic delegate type
    // of the user whose Invoke takes a class (the type argument int is not the class)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateType_ClassInterfaceOrArrayOfClassInTheSignature_ReportsGsh0003(string dialect)
    {
        var ranges = await RangesAsync(dialect, "class type in a delegate type");

        Assert.Equal(
            [
                (Analyzer, 67, 9, 67, 26),
                (Analyzer, 68, 14, 68, 34),
                (Analyzer, 69, 14, 69, 26),
                (Analyzer, 70, 9, 70, 12),
                (Analyzer, 137, 14, 137, 33),
                (Analyzer, 171, 9, 171, 36)
            ],
            ranges);
    }

    // Line 81 takes Invoke of a variable that was written; line 80, the Invoke of a variable that holds a lambda, is not
    // reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InvokeMethodGroup_OfADelegateThatMayBeNull_ReportsGsh0003(string dialect)
    {
        var ranges = await RangesAsync(dialect, "Invoke method group");

        Assert.Equal([(Analyzer, 81, 34, 81, 46)], ranges);
    }

    // Line 88 returns a lambda from a lambda; line 89 returns a method, which is a function pointer; line 162 returns a
    // local that holds a lambda and line 163 a cast lambda; line 164 returns a local that holds a method
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Lambda_ReturningALambda_ReportsGsh0003(string dialect)
    {
        var ranges = await RangesAsync(dialect, "lambda that returns a lambda");

        Assert.Equal(
            [
                (Analyzer, 88, 43, 88, 58),
                (Analyzer, 162, 46, 162, 103),
                (Analyzer, 163, 45, 163, 78)
            ],
            ranges);
    }

    // Line 96 is the null of a delegate whose result is a delegate, on every dialect and once; the comparison with null on
    // line 97 is not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task NullDelegate_WhoseResultIsADelegate_ReportsGsh0003OnEveryDialect(string dialect)
    {
        var ranges = await RangesAsync(dialect, "null of a delegate type whose result is a delegate");

        Assert.Equal([(Analyzer, 96, 42, 96, 46)], ranges);
    }

    // Line 38 takes a delegate by out
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateOutParameter_ReportsGsh0003(string dialect)
    {
        var byOut = await RangesAsync(dialect, "ref or out delegate parameter");

        Assert.Equal([(Analyzer, 38, 34, 38, 48)], byOut);
    }

    // Line 35 returns a delegate from a device function (GSH0004, the return type is not blittable) and line 107 declares
    // a local of a struct that has a delegate field (GSH0078, the struct has no layout): both are diagnosed already, so
    // neither reaches the C++ build
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateReturnTypeAndStructField_AreDiagnosedByTheExistingRules(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(FormsTestCase, dialect);

        Assert.Equal([(35, 35, 35, 39)], diagnostics.Ranges("GSH0004").Select(static r => (r.StartLine, r.StartColumn, r.EndLine, r.EndColumn)));
        Assert.Equal([(107, 9, 107, 23)], diagnostics.Ranges("GSH0078").Select(static r => (r.StartLine, r.StartColumn, r.EndLine, r.EndColumn)));
    }

    // Line 118 adds a lambda to a delegate: a multicast delegate has no targets known at compile time
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Delegate_Multicast_ReportsGsh0003(string dialect)
    {
        var ranges = await RangesAsync(dialect, "delegate combination");

        Assert.Equal([(Analyzer, 118, 9, 118, 30)], ranges);
    }

    // Line 137 has a record class as the type argument of a delegate: one diagnostic on the line, not one of this rule and
    // one of another
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordClassTypeArgument_ReportsOneDiagnosticOnTheLine(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(FormsTestCase, dialect);

        var onTheLine = diagnostics
            .Where(static d => d.StartLine == 137)
            .Select(static d => (d.Id, d.StartColumn, d.EndColumn))
            .ToList();

        Assert.Equal([("GSH0003", 14, 33)], onTheLine);
    }
}
