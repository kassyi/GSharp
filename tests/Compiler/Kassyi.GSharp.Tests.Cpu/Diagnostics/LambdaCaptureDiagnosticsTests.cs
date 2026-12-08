#nullable enable
using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A lambda that is kept after the scope of a variable it captures reads the variable that C# keeps for it. G# copies the
/// variable into the C++ closure when nothing can change it after the lambda is made, and reports GSH0127 when something can
/// (and, on the CPU state machine, when the frame holds the variable).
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
        // delegate (the argument of the call for FrozenWrittenInCreationStatement). The forms that stay in their scope or
        // whose variable nothing writes after the lambda is made report nothing
        Assert.Equal(
            [
                (Analyzer, 69, 13, 69, 24),
                (Analyzer, 84, 13, 84, 26),
                (Analyzer, 101, 17, 101, 30),
                (Analyzer, 117, 17, 117, 32),
                (Analyzer, 133, 13, 133, 24),
                (Analyzer, 152, 17, 152, 31),
                (Analyzer, 168, 13, 168, 26),
                (Analyzer, 184, 25, 184, 38),
                (Analyzer, 224, 17, 224, 30),
                (Analyzer, 238, 13, 238, 26),
                (Analyzer, 258, 21, 258, 34),
                (Analyzer, 352, 17, 352, 28),
                (Analyzer, 372, 13, 372, 26),
                (Analyzer, 390, 17, 390, 36)
            ],
            diagnostics.Ranges(GSharpDiagnostics.CapturedVariableOutlivesScope.Id));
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

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect, options.Count == 0 ? null : options);
        return run.Analyzer
            .Select(static d => ReportedDiagnostic.From(Analyzer, d))
            .ToImmutableArray();
    }
}
