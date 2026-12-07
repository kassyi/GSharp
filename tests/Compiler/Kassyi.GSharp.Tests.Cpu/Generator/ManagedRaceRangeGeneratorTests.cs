#nullable enable
using System.Collections.Generic;
using System.Linq;
using Kassyi.GSharp.Compiler;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Cpu.Generator;

/// <summary>
/// What the managed launch of a kernel hands to the race detector, and how the generated code marks the accesses it does
/// not check: the pinned ranges of the array, span, reference and struct arguments in the launcher of the state machine
/// and of the stack form, the table of sites, and the assignment whose value waits for the other threads. The generated
/// code is compiled by the run, so a launcher that does not compile fails here.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ManagedRaceRangeGeneratorTests
{
    private static readonly SyntaxTree s_tree =
        RoslynTestUtility.GetTestCaseContext("Generators/ManagedRaceRangeCases.cs").Tree;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void StateMachineLauncher_ArrayArguments_PinsEachAndPassesItsRangeToInitializeGrid()
    {
        var launcher = GetKernelFile(barrierModel: null);
        var body = GetLauncherBody(launcher, "ArgumentsKernel");

        Assert.Contains("fixed (global::System.Int32* __gsharp_race_pin_0 = a)", body, StringComparison.Ordinal);
        Assert.Contains("new((global::System.IntPtr)__gsharp_race_pin_0, (global::System.IntPtr)(a?.Length ?? 0) * sizeof(global::System.Int32), sizeof(global::System.Int32), \"a\")", body,
            StringComparison.Ordinal);
        Assert.Contains("\"s\"", body, StringComparison.Ordinal);
        Assert.Contains("\"r\"", body, StringComparison.Ordinal);
        Assert.Contains("\"total\"", body, StringComparison.Ordinal);
        Assert.Contains("\"h.Data\"", body, StringComparison.Ordinal);
        Assert.Contains("\"h.Weights\"", body, StringComparison.Ordinal);
        Assert.Contains("InitializeGrid(__gsharp_total_blocks, sharedMemBytes, false, __gsharp_race_ranges);", body,
            StringComparison.Ordinal);
        // The pins stay in scope from the start of the grid to its end
        Assert.True(
            body.IndexOf("fixed (int* __gsharp_race_pin_0", StringComparison.Ordinal) <
            body.IndexOf("InitializeGrid(", StringComparison.Ordinal));
        Assert.True(
            body.IndexOf("EndGrid();", StringComparison.Ordinal) <
            body.LastIndexOf("return;", StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StateMachineLauncher_ScalarArgument_HasNoRange()
    {
        var body = GetLauncherBody(GetKernelFile(barrierModel: null), "ScalarOnlyKernel");

        Assert.Contains("\"output\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"n\"", body, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void StateMachineLauncher_EveryBlock_StartsAnEpochAndAReleasedBarrierStartsAnother()
    {
        var kernelFile = GetKernelFile(barrierModel: null);

        Assert.Contains("ManagedGpuContext.ResetWarpExchange();\nglobal::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_race_begin_block();",
            kernelFile.Replace("\r\n", "\n"), StringComparison.Ordinal);
        Assert.Contains("__gsharp_race_barrier();", kernelFile, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void StackLauncher_Arguments_PinsArraysAndPassesRangesToRun()
    {
        var body = GetLauncherBody(GetKernelFile(barrierModel: "Stack"), "ArgumentsKernel");

        Assert.Contains("fixed (global::System.Int32* __gsharp_race_pin_0 = __gsharp_csharp_arg_0)", body, StringComparison.Ordinal);
        Assert.Contains("\"s\"", body, StringComparison.Ordinal);
        Assert.Contains("\"total\"", body, StringComparison.Ordinal);
        Assert.Contains("\"h.Data\"", body, StringComparison.Ordinal);
        Assert.Contains("sharedMemBytes, \"RangeKernels.ArgumentsKernel\", false, false, __gsharp_race_ranges, ",
            body, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StackLauncher_KernelWithABarrier_PassesRangesAfterBothFlags()
    {
        var body = GetLauncherBody(GetKernelFile(barrierModel: "Stack"), "BarrierKernel");

        Assert.Contains("\"a\"", body, StringComparison.Ordinal);
        Assert.Contains("__gsharp_race_ranges, ", body, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedBodies_AccessorReceiverVolatileFieldAndVolatileCalls_AreMarkedUnchecked()
    {
        var sources = Run(null);
        var text = string.Join("\n", sources.Select(static s => s.SourceText));

        // cells[t].Prop = ... (receiver of a property of a struct), cells[t].Flag (volatile field), Volatile.Read and Write
        Assert.Equal(1, Count(text, "ManagedRaceAccessKind.Write, global::Kassyi.GSharp.Core.ManagedRaceSiteCheck.AccessorReceiver"));
        Assert.Equal(3, Count(text, "global::Kassyi.GSharp.Core.ManagedRaceSiteCheck.Volatile"));
        // The plain accesses of the same kernel are checked: no argument
        Assert.Contains("ManagedRaceAccessKind.Read),", text, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void StackForm_AssignmentWhoseValueWaitsAtAWarpCollective_ReportsTheWriteAfterTheValue()
    {
        var kernelFile = GetKernelFile(barrierModel: "Stack");

        // s[t] = Warp.ShuffleSync(...) of a span: the write is reported with the value; s[t + 1] = a[t] has no wait; the
        // array element is stored with its value as before
        Assert.Equal(1, Count(kernelFile, "__gsharp_race_assign("));
        Assert.Contains("__gsharp_race_write_ref(ref s[t + 1]", kernelFile, StringComparison.Ordinal);
        Assert.Contains("__gsharp_race_store<", kernelFile, StringComparison.Ordinal);
    }

    private static int Count(string text, string part)
    {
        var count = 0;
        for (var index = text.IndexOf(part, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(part, index + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string GetKernelFile(string? barrierModel) =>
        Assert.Single(Run(barrierModel), static s => s.HintName.EndsWith("__RangeKernels.g.cs", StringComparison.Ordinal))
            .SourceText;

    // The launcher method of the kernel, to the end of the file: the text after its name
    private static string GetLauncherBody(string kernelFile, string kernel)
    {
        var start = kernelFile.IndexOf("Launch" + kernel + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no launcher of {kernel}");
        var next = kernelFile.IndexOf("public static unsafe", start + 1, StringComparison.Ordinal);
        return next < 0 ? kernelFile[start..] : kernelFile[start..next];
    }

    private static (string HintName, string SourceText)[] Run(string? barrierModel)
    {
        var compilation = CSharpCompilation.Create("ManagedRaceRangeCase")
            .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true))
            .AddReferences(RoslynTestUtility.BaseReferences)
            .AddSyntaxTrees(s_tree);
        var options = barrierModel is null
            ? null
            : new Dictionary<string, string> { ["build_property.GSharpManagedBarrierModel"] = barrierModel };

        var driver = CSharpGeneratorDriver.Create(
                generators: [new GpuKernelGenerator().AsSourceGenerator()],
                additionalTexts: null,
                parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
                optionsProvider: new TestAnalyzerConfigOptionsProvider("Cpu", options))
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);

        var result = driver.GetRunResult().Results.Single();
        Assert.Null(result.Exception);
        Assert.Empty(generatorDiagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        return result.GeneratedSources
            .OrderBy(static s => s.HintName, StringComparer.Ordinal)
            .Select(static s => (s.HintName, s.SourceText.ToString()))
            .ToArray();
    }
}
