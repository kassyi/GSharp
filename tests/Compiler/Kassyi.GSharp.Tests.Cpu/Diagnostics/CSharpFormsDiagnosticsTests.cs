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
                (Analyzer, 118, 13, 118, 21),
                // the value of q++ and q += 1, a chained assignment, a member of the element (a store, ++, a mutating
                // call, a ref this extension), a prefix step, a ref and an out argument, a deconstruction nested three deep and a
                // pointer of another type
                (Analyzer, 292, 13, 292, 23), (Analyzer, 304, 13, 304, 28), (Analyzer, 317, 13, 317, 21),
                (Analyzer, 351, 13, 351, 38), (Analyzer, 362, 13, 362, 36), (Analyzer, 373, 13, 373, 36),
                (Analyzer, 384, 13, 384, 47), (Analyzer, 395, 13, 395, 24), (Analyzer, 417, 13, 417, 19),
                (Analyzer, 428, 20, 428, 28), (Analyzer, 439, 20, 439, 28), (Analyzer, 451, 13, 451, 62),
                (Analyzer, 463, 13, 463, 19), (Analyzer, 504, 13, 504, 21)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, WriteMessage));
    }

    private const string MemberAddressTestCase = "Diagnostics/FixedStringMemberAddressUnsupported.cu.cs";

    // The address of a member of an element (&((T*)p)[0].A, &(*(T*)p).B) is a pointer into the string, so the store
    // through it is reported at the store; the kernel that only reads it reports nothing (lines 38 to the end)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Fixed_StoreThroughTheAddressOfAnElementMember_ReportsGsh0003AtTheStore(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(MemberAddressTestCase, dialect);

        Assert.Equal(
            [(Analyzer, 22, 13, 22, 19), (Analyzer, 34, 13, 34, 19)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, WriteMessage));
        Assert.DoesNotContain(diagnostics, static d => d.StartLine >= 38);
    }

    // The generator reads the same members while it writes the managed state machine: a member read of an element must
    // not end the build with an internal compiler error (the read kernel is FixedStringReadMemberKernel of the other case)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task Fixed_MemberOfAnElement_DoesNotEndTheBuildWithAnInternalError(string dialect)
    {
        foreach (var testCase in new[] { TestCase, MemberAddressTestCase })
        {
            var diagnostics = await KernelDiagnostics.RunTestCaseAsync(testCase, dialect);

            Assert.DoesNotContain(diagnostics, static d => d.Id == "GSH0048");
        }
    }

    // fixed (char* p = text + text): a string that the device cannot make is GSH0002 at the expression, from the analyzer
    // (the transpiler's own failure is dropped because the rule reports it); a string parameter is read as it is
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Fixed_OverAStringTheDeviceCannotMake_ReportsGsh0002AtTheExpression(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/FixedStringConcatUnsupported.cu.cs", dialect);

        Assert.Equal(
            [(Analyzer, 13, 26, 13, 37)],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id));
        Assert.DoesNotContain(diagnostics, static d => d.StartLine >= 19);
    }

    // A pointer given to a callee that stores through it (FillFirst, a callee that walks the pointer, a generic callee),
    // the value of an assignment given to one, and the pointer made into a Span or an integer
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Fixed_StringPointerPassedToACalleeThatStores_ReportsGsh0003AtTheArgument(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 61, 23, 61, 24),
                (Analyzer, 329, 23, 329, 28), (Analyzer, 340, 25, 340, 26), (Analyzer, 406, 25, 406, 26),
                (Analyzer, 474, 39, 474, 40), (Analyzer, 485, 34, 485, 35), (Analyzer, 514, 25, 514, 26)],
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

    // The reads that are the opposite of the stores above: a moved or reassigned pointer, a conditional, a ref readonly
    // element, an in argument, a member of the element, a readonly method and a generic callee that only read (lines
    // 519 to the end are the read-only kernels)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task Fixed_StringPointerMovedAndReadInMoreForms_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.DoesNotContain(diagnostics, static d => d.StartLine >= 519);
    }

    // A ref local of a for statement that a barrier is inside: one GSH0003 from the generator on the CPU dialect, at the
    // ref local (the CPU state machine cannot keep it), none on CUDA; the ref local of a for statement over an element
    // of a local array (lines 177 to 198) is supported on both
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ForStatement_RefLocalAcrossABarrier_IsReportedOnlyWhereTheStateMachineCannotKeepIt(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        IReadOnlyList<(DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn)> expected =
            dialect == "Cpu" ? [(DiagnosticOrigin.Generator, 167, 22, 167, 23)] : [];
        var inKernels = diagnostics.Where(static d => d.StartLine is >= 160 and <= 198).ToImmutableArray();
        Assert.Equal(expected, inKernels.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
        Assert.DoesNotContain(inKernels, static d => d.StartLine >= 519);
    }
}
