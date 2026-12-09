#nullable enable
using Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A lambda that is kept after the scope of a variable it captures reads the variable that C# keeps for it. G# copies
/// the variable into the C++ closure when nothing can change it after the lambda is made, and reports GSH0127 when
/// something can (and, on the CPU state machine, when the frame holds the variable).
/// </summary>
[Category(TestCategory.Compiler)]
public class LambdaCaptureDiagnosticsTests
{
    private const string Forms = "Diagnostics/LambdaCaptureForms.cs";
    private const string StateMachine = "Diagnostics/LambdaCaptureStateMachine.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task CapturedVariable_LambdaKeptPastScopeAndVariableCanChange_ReportsGsh0127AtTheStore(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Forms, dialect);

        // One range for each store of a lambda that keeps a variable that can differ from a copy: the assignment of the
        // delegate (the argument of the call for FrozenWrittenInCreationStatement). The forms that stay in their scope
        // or whose variable nothing writes after the lambda is made report nothing
        (DiagnosticOrigin, int, int, int, int)[] expected =
            [
                (Analyzer, 69, 13, 69, 24),
                (Analyzer, 84, 13, 84, 26),
                (Analyzer, 101, 17, 101, 30),
                (Analyzer, 117, 17, 117, 32),
                (Analyzer, 152, 17, 152, 31),
                (Analyzer, 168, 13, 168, 26),
                (Analyzer, 184, 25, 184, 38),
                (Analyzer, 224, 17, 224, 30),
                (Analyzer, 238, 13, 238, 26),
                (Analyzer, 258, 21, 258, 34),
                (Analyzer, 352, 17, 352, 28),
                (Analyzer, 372, 13, 372, 26),
                (Analyzer, 390, 17, 390, 36),
                (Analyzer, 418, 13, 418, 24),
                (Analyzer, 438, 13, 438, 24),
                (Analyzer, 479, 13, 479, 24),
                (Analyzer, 495, 13, 495, 24),
                (Analyzer, 515, 21, 515, 32),
                (Analyzer, 566, 17, 566, 28),
                (Analyzer, 593, 13, 593, 26),
                (Analyzer, 614, 13, 614, 24),
                (Analyzer, 643, 9, 643, 22),
                (Analyzer, 652, 9, 652, 22),
                (Analyzer, 667, 13, 667, 24),
                (Analyzer, 709, 13, 709, 24),
                (Analyzer, 725, 13, 725, 26),
                (Analyzer, 741, 13, 741, 24),
                (Analyzer, 756, 13, 756, 24),
                (Analyzer, 771, 13, 771, 24),
                (Analyzer, 791, 17, 791, 22),
                (Analyzer, 814, 17, 814, 22),
                (Analyzer, 833, 13, 833, 24),
                (Analyzer, 848, 13, 848, 24),
                (Analyzer, 864, 13, 864, 24),
                (Analyzer, 865, 13, 865, 26)
            ];
        var actual = diagnostics.Ranges(GSharpDiagnostics.CapturedVariableOutlivesScope.Id);

        // A missing or an extra range is named first, so that a failure says which form changed
        Assert.Equal("missing lines:",
            "missing lines:" + string.Join(",", expected.Except(actual).Select(r => " " + r.Item2)));
        Assert.Equal("extra lines:",
            "extra lines:" + string.Join(",", actual.Except(expected).Select(r => " " + r.Item2)));
        Assert.Equal(expected, actual);
    }

    // A device function cannot return a delegate, so a parameter that a returned lambda captures is GSH0004 and never a
    // capture of a copy (a value of a type that is passed by address is a parameter of a kernel, which a lambda cannot
    // capture)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task CapturedParameter_ReturnedLambdaOfDeviceFunction_ReportsGsh0004NotGsh0127(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Forms, dialect);

        Assert.Contains(diagnostics, static d => d.Id == GSharpDiagnostics.KernelReturnMustBeVoidOrBlittable.Id &&
                                                 d.StartLine == 543);
        Assert.DoesNotContain(diagnostics, static d => d.Id == GSharpDiagnostics.CapturedVariableOutlivesScope.Id &&
                                                       d.StartLine == 543);
    }

    // A delegate stored in a struct that a call receives as its implicit reference cannot happen: the struct cannot
    // hold the delegate (the field has a reference type)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task CapturedVariable_DelegateStoredInGenericStructHolder_ReportsGsh0078NotGsh0127(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Forms, dialect);

        Assert.Contains(diagnostics, static d => d.Id == GSharpDiagnostics.StructLayoutNotRepresentable.Id &&
                                                 d.Message.Contains("CaptureGenericHolder<System.Func<int>>",
                                                     StringComparison.Ordinal));
    }

    // The message names the variable and why the copy would differ, so that the user sees which rule applies
    [Theory]
    [InlineData("Cpu", 69, "'j' can change after the delegate is created")]
    [InlineData("Cpu", 224, "a local function that the delegate calls captures 'j' and cannot be copied with it")]
    [Scenario(TestScenario.SadPath)]
    public async Task CapturedVariable_Reported_MessageSaysWhy(string dialect, int line, string reason)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Forms, dialect);

        var message = Assert.Single(diagnostics, d => d.Id == GSharpDiagnostics.CapturedVariableOutlivesScope.Id &&
                                                       d.StartLine == line);
        Assert.Contains(reason, message.Message, StringComparison.Ordinal);
    }

    // The state machine keeps the delegate and the variable of a loop with a barrier in a frame, where G# does not copy
    // them; the stack models run the kernel with real locals and report nothing
    [Theory]
    [InlineData("Cpu", null, null, 1)]
    [InlineData("Cuda", null, null, 1)]
    [InlineData("Cpu", "Stack", null, 1)]
    [InlineData("Cpu", null, "Stack", 1)]
    [InlineData("Cpu", "Stack", "Stack", 0)]
    [InlineData("Cuda", "Stack", "Stack", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task CapturedVariable_BarrierInLoop_ReportsGsh0127UnlessBothAreStack(
        string dialect,
        string? nativeModel,
        string? managedModel,
        int expected)
    {
        var diagnostics = await RunStateMachineCaseAsync(dialect, nativeModel, managedModel);

        var ranges = diagnostics.Ranges(GSharpDiagnostics.CapturedVariableOutlivesScope.Id);
        Assert.Equal(expected, ranges.Count);
        Assert.All(ranges, static range => Assert.Equal((Analyzer, 21, 13, 21, 24), range));
    }

    // A context without barrier models (a caller that does not know them) and a body that does not bind (no liveness)
    // are unknown, and unknown is the state machine: the copy is not made, so the pair is reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CapturedVariable_BarrierModelsUnknown_ReportsLikeTheStateMachine()
    {
        var reported = RunRuleOnStateMachineCase(RoslynTestUtility.ReadTestCase(StateMachine), "BarrierInLoopKernel");

        var diagnostic = Assert.Single(reported);
        Assert.Equal(GSharpDiagnostics.CapturedVariableOutlivesScope.Id, diagnostic.Id);
        Assert.Contains("CPU state machine", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CapturedVariable_BodyDoesNotBind_ReportsLikeTheStateMachine()
    {
        var source = RoslynTestUtility.ReadTestCase(StateMachine)
            .Replace("int t = ThreadIndex.X;", "int t = ThreadIndex.X; int unbound = undefinedName;",
                StringComparison.Ordinal);

        var reported = RunRuleOnStateMachineCase(source, "BarrierInLoopKernel");

        var diagnostic = Assert.Single(reported);
        Assert.Contains("CPU state machine", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    // The loop of this kernel has no barrier, so the variable is not in the frame and nothing is reported while
    // liveness is known (the first case below); a statement that does not bind makes liveness unknown, and the copy
    // then counts as in the frame, which is the only way this kernel reports. The unbound statement does not touch the
    // captured variable, so no other path reports it
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CapturedVariable_BodyDoesNotBindAndNothingCrossesABarrier_ReportsLikeTheStateMachine()
    {
        var source = RoslynTestUtility.ReadTestCase(StateMachine);
        Assert.Empty(RunRuleOnStateMachineCase(source, "BarrierAfterLoopKernel"));

        var broken = source.Replace(
            "int t = ThreadIndex.X;", "int t = ThreadIndex.X; int unbound = undefinedName;", StringComparison.Ordinal);

        var diagnostic = Assert.Single(RunRuleOnStateMachineCase(broken, "BarrierAfterLoopKernel"));
        Assert.Contains("CPU state machine", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    private static List<Diagnostic> RunRuleOnStateMachineCase(string source, string methodName)
    {
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var tree = compilation.SyntaxTrees[0];
        var model = compilation.GetSemanticModel(tree);
        var method = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .First(m => m.Identifier.ValueText == methodName);
        var symbol = Assert.IsAssignableFrom<IMethodSymbol>(model.GetDeclaredSymbol(method));
        var reported = new List<Diagnostic>();
        var context = new ValidationContext(model, symbol, reported.Add);

        CapturedVariableOutlivesScopeRule.Instance.Analyze(method, ref context);

        return reported;
    }

    private static async Task<ImmutableArray<ReportedDiagnostic>> RunStateMachineCaseAsync(
        string dialect,
        string? nativeModel,
        string? managedModel)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(StateMachine));
        var options = new Dictionary<string, string>();
        if (nativeModel is not null)
        {
            options["build_property.GSharpNativeBarrierModel"] = nativeModel;
        }

        if (managedModel is not null)
        {
            options["build_property.GSharpManagedBarrierModel"] = managedModel;
        }

        var run = await KernelDiagnostics.RunCompilationAsync(
            compilation, dialect, options.Count == 0 ? null : options);
        return run.Analyzer
            .Select(static d => ReportedDiagnostic.From(Analyzer, d))
            .ToImmutableArray();
    }
}
