using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// C# forms that the device cannot run are reported once, at the construct, as GSH0003 and never as a C++ build
/// error: an <c>extern</c> local function (it has no body) and a store through the pointer of <c>fixed</c> over a
/// string, directly or by a pointer that is read from it (it would change the interned string, which the device
/// holds as a read-only constant).
/// </summary>
[Category(TestCategory.Compiler)]
public class CSharpFormsDiagnosticsTests
{
    private const string TestCase = "Diagnostics/CSharpFormsUnsupported.cu.cs";

    private const string WriteMessage = "write through the pointer of a fixed statement";
    private const string UseMessage = "use of the pointer of a fixed statement";

    // An extern local function is one GSH0003 at the modifier, wherever it is called from (before its declaration, and
    // from another local function)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LocalFunction_Extern_ReportsGsh0003AtTheModifierOnce(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 16, 16, 16, 22), (Analyzer, 147, 16, 147, 22), (Analyzer, 155, 16, 155, 22)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "extern local function"));
        Assert.Empty(diagnostics.Where(static d => d.StartLine is >= 142 and <= 159 &&
                                                   !d.Message.Contains("extern", StringComparison.Ordinal)));
    }

    // A store through p, through a pointer that is read from it (a copy, the address of an element, a cast), by ++, by a
    // reference to an element and by a deconstruction would change the interned string
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Fixed_StoreThroughTheStringPointer_ReportsGsh0003AtTheStore(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 26, 13, 26, 21), (Analyzer, 50, 13, 50, 21), (Analyzer, 72, 26, 72, 34),
                (Analyzer, 84, 13, 84, 27), (Analyzer, 95, 13, 95, 38), (Analyzer, 106, 13, 106, 19),
                (Analyzer, 118, 13, 118, 21)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, WriteMessage));
    }

    // A pointer given to a callee that stores through it (FillFirst)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Fixed_StringPointerPassedToACalleeThatStores_ReportsGsh0003AtTheArgument(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 61, 23, 61, 24)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, UseMessage));
    }

    // Reads through p, a local derived from it, a cast pointer, the address of an element, a pointer difference and a
    // comparison stay supported (lines 124 to 138 are the read-only kernel)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task Fixed_StringPointerOnlyRead_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.DoesNotContain(diagnostics, static d => d.StartLine is >= 123 and <= 139);
    }

    // A ref local of a for statement that a barrier is inside: GSH0003 from the generator on the CPU dialect (the CPU state
    // machine cannot keep it), none on CUDA; a ref local of a for statement over an element of a local array is
    // supported
    [Theory]
    [InlineData("Cpu", 1)]
    [InlineData("Cuda", 0)]
    [Scenario(TestScenario.Boundary)]
    public async Task ForStatement_RefLocalAcrossABarrier_IsReportedOnlyWhereTheStateMachineCannotKeepIt(
        string dialect, int expected)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(expected, diagnostics.Count(static d => d.StartLine is >= 160 and <= 201));
    }
}
