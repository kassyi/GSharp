namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A constant-size local array that lives across a barrier, and a switch on a <c>Nullable</c> value with a barrier in a
/// section, have no translation on the CPU state machine yet. The generator states GSH0003 in the native source at the
/// array creation and at the governing expression; the CUDA dialect states nothing.
/// </summary>
[Category(TestCategory.Compiler)]
public class StateMachineBarrierFormsDiagnosticsTests
{
    private const string TestCase = "Diagnostics/StateMachineBarrierForms.cu.cs";

    // The place of each failure that the generator states, as (line,column): ID, in order
    private static async Task<string[]> StatedAsync(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        return KernelDiagnostics.FindStatedFailures(run)
            .Select(static f => f.Failure[f.Failure.IndexOf('(', StringComparison.Ordinal)..])
            .Distinct()
            .Order()
            .ToArray();
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArray_LivesAcrossABarrier_StatesGsh0003AtTheArrayCreation()
    {
        var stated = await StatedAsync("Cpu");

        // mutant: RoslynToCudaVisitor.IsContextFieldValue always false -> the same two places are stated as GSH0001
        // The tuple array and the int array that a barrier follows are stated; the array declared after the barrier is
        // a local of one state and is not
        Assert.Contains("(16,19): GSH0003", stated);
        Assert.Contains("(26,21): GSH0003", stated);
        Assert.DoesNotContain(stated, static place => place.EndsWith("GSH0001", StringComparison.Ordinal));
        Assert.DoesNotContain(stated, static place => place.StartsWith("(38,", StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task NullableSwitch_WithABarrierInASection_StatesGsh0003AtTheGoverningExpression()
    {
        var stated = await StatedAsync("Cpu");

        // mutant: BranchRewriter.VisitSwitchStatement without the Nullable check -> the dispatch compares a Nullable
        // with ==, and nothing is stated here
        // The switch that holds a barrier is stated; the same switch without a barrier (line 86), and a switch on an
        // int with a barrier (line 68), are translated
        Assert.Contains("(48,17): GSH0003", stated);
        Assert.DoesNotContain(stated, static place => place.StartsWith("(68,", StringComparison.Ordinal));
        Assert.DoesNotContain(stated, static place => place.StartsWith("(86,", StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task BarrierForms_OnTheCudaDialect_StateNothing()
    {
        Assert.Empty(await StatedAsync("Cuda"));
    }
}
