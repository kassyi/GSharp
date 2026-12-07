using System;
using System.Linq;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// The forms that read <c>Warp.ActiveMask()</c> where the CUDA dialect cannot pass the hidden iteration mask of the
/// caller (a method group, an operator macro, a collection initializer, a collection builder, a struct property, a
/// constructor, a conversion, a constrained static abstract call) are rejected on every dialect: none of them compiles
/// into a call that reads the lanes of other iterations without saying so.
/// </summary>
[Category(TestCategory.Compiler)]
public class IterationMaskUnsupportedFormsTests
{
    private const string TestCase = "Diagnostics/IterationMaskUnsupportedForms.cu.cs";

    // Line 20: a method group; 37: a collection initializer Add; 45: a collection builder; 74: a generic device
    // function; 80: its call through a constraint; 86: a property; 95: a constructor; 101: a conversion
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FormsWithoutACallToPassTheMask_AreRejected(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.Equal(
            [
                "(101,66): GSH0062",
                "(20,27): GSH0062",
                "(37,33): GSH0003",
                "(45,27): GSH0003",
                "(74,24): GSH0123",
                "(80,33): GSH0003",
                "(86,25): GSH0062",
                "(95,16): GSH0062"
            ],
            KernelDiagnostics.FindStatedFailures(run).Select(static f => f.Failure).OrderBy(static f => f, StringComparer.Ordinal).ToArray());
    }

    // Line 29: the operator macro, whose target reads the mask, is reported by the analyzer
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task OperatorMacroTargetThatReadsTheMask_IsRejectedByTheAnalyzer(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.Contains(
            run.Analyzer,
            d => d.Id == GSharpDiagnostics.UnsupportedSyntax.Id &&
                 d.Location.GetLineSpan().StartLinePosition.Line + 1 == 29);
    }

    // A loop in a getter that reads the mask has no plan of its own (a struct member is not planned): the form is
    // rejected, on every dialect, instead of reading the lanes of other iterations (#2449). Line 24: the call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LoopInStructPropertyThatReadsTheMask_IsRejected(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Diagnostics/IterationMaskStructPropertyLoop.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.Equal(
            ["(24,24): GSH0062"],
            KernelDiagnostics.FindStatedFailures(run).Select(static f => f.Failure).ToArray());
    }
}
