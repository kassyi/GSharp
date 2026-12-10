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
    private static readonly SyntaxTree s_fallbackTree =
        RoslynTestUtility.GetTestCaseContext("Generators/ManagedStackFallbackCases.cs").Tree;

    private static readonly SyntaxTree s_tree =
        RoslynTestUtility.GetTestCaseContext("Generators/ManagedRaceRangeCases.cs").Tree;

    private static readonly SyntaxTree s_waitingTree =
        RoslynTestUtility.GetTestCaseContext("Generators/ManagedRaceWaitingValueCases.cs").Tree;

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
        var pin = body.IndexOf("fixed (global::System.Int32* __gsharp_race_pin_0", StringComparison.Ordinal);
        var initialize = body.IndexOf("InitializeGrid(", StringComparison.Ordinal);
        Assert.True(pin >= 0, "no pin of the first array");
        Assert.True(initialize >= 0, "no InitializeGrid");
        Assert.True(pin < initialize);
        AssertFixedScopeOpenAt(body, "EndGrid();");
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
        AssertFixedScopeOpenAt(body, "sharedMemBytes, \"RangeKernels.ArgumentsKernel\", false, false, __gsharp_race_ranges, ");
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StackLauncher_KernelWithABarrier_PassesRangesAfterBothFlags()
    {
        var body = GetLauncherBody(GetKernelFile(barrierModel: "Stack"), "BarrierKernel");

        Assert.Contains("\"a\"", body, StringComparison.Ordinal);
        // The kernel reaches no warp collective and is not cooperative: both flags are false, and the ranges follow them
        Assert.Contains("\"RangeKernels.BarrierKernel\", false, false, __gsharp_race_ranges, ", body,
            StringComparison.Ordinal);
    }

    // The automatic result is no argument: each range belongs to its own parameter
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StackLauncher_KernelThatReturnsAValue_RegistersTheRangesOfItsParameters()
    {
        var body = GetLauncherBody(GetKernelFile(barrierModel: "Stack"), "ReturningKernel");

        Assert.Contains("\"a\"", body, StringComparison.Ordinal);
        Assert.Contains("\"s\"", body, StringComparison.Ordinal);
        Assert.Contains("__gsharp_race_ranges, ", body, StringComparison.Ordinal);
        AssertFixedScopeOpenAt(body, "__gsharp_race_ranges, ");
    }

    // The array of a ref parameter is registered by both paths, from the variable the launch pins
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(null, "fixed (global::System.Int32* __gsharp_race_pin_0 = a)")]
    [InlineData("Stack", "fixed (global::System.Int32* __gsharp_race_pin_0 = (*__gsharp_csharp_pin_0))")]
    public void Launcher_RefArray_RegistersTheArrayItHolds(string? barrierModel, string pin)
    {
        var body = GetLauncherBody(GetKernelFile(barrierModel), "RefArrayKernel");

        Assert.Contains(pin, body, StringComparison.Ordinal);
        Assert.Contains("\"a\"", body, StringComparison.Ordinal);
        Assert.Contains("\"output\"", body, StringComparison.Ordinal);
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
        Assert.Equal(6, Count(kernelFile, "__gsharp_race_assign<"));
        Assert.Contains("__gsharp_race_write_ref(ref s[t + 1]", kernelFile, StringComparison.Ordinal);
        Assert.Contains("__gsharp_race_store<", kernelFile, StringComparison.Ordinal);
    }

    // A compound assignment of a field and of an element, a deconstruction (two targets) and an out parameter, whose value
    // waits, are not checked (5 sites); so are the simple assignments whose value waits behind an operator
    // and a getter (2 sites), and behind an implicit conversion and the operator false of && (2 sites; the || of the same
    // kernel waits nowhere and stays checked). The simple assignment of a call that waits is written after the value, an array
    // element is stored with it, and a plain compound assignment is checked
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StackForm_WriteReportedBeforeAValueThatWaits_IsMarkedNotChecked()
    {
        var kernelFile = GetKernelFile("Stack", "WaitingValueKernels", s_waitingTree);

        Assert.Equal(9, Count(kernelFile, "global::Kassyi.GSharp.Core.ManagedRaceSiteCheck.WaitingValue"));
        Assert.Equal(1, Count(kernelFile, "__gsharp_race_assign<"));
    }

    // The state machine puts a call that waits into a temporary before the statement: every write is reported after it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StateMachine_WriteWhoseValueWaits_IsChecked()
    {
        var kernelFile = GetKernelFile(null, "WaitingValueKernels", s_waitingTree);

        Assert.Equal(0, Count(kernelFile, "ManagedRaceSiteCheck.WaitingValue"));
    }

    // The block that follows the last pin of the race detector has not been closed where `marker` is written: the pinned
    // memory is still pinned there
    private static void AssertFixedScopeOpenAt(string body, string marker)
    {
        var lastPin = body.LastIndexOf("* __gsharp_race_pin_", StringComparison.Ordinal);
        Assert.True(lastPin >= 0, "no pin of the race detector");
        var open = body.IndexOf('{', lastPin);
        var at = body.IndexOf(marker, open, StringComparison.Ordinal);
        Assert.True(open >= 0 && at > open, $"{marker} is not written after the pins");

        var depth = 1;
        for (var index = open + 1; index < at; index++)
        {
            depth += body[index] switch { '{' => 1, '}' => -1, _ => 0 };
            Assert.True(depth >= 1, $"the scope of the pins is closed before {marker}");
        }
    }

    // The target of the assignment is the exact type of the helper, so a value that only converts to it (null or a
    // constant in a conditional or a switch expression, an int into a long) must compile and carry the target type
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void StackForm_ValueThatConvertsToTheTarget_CompilesWithTheTargetTypeWritten()
    {
        var kernelFile = GetKernelFile(barrierModel: "Stack");

        // The generated file is compiled by the run, so a type argument that cannot be inferred (CS0411) fails there; the
        // target type is written for the constants that only convert to it
        Assert.Contains("__gsharp_race_assign<short>(ref s[t]", kernelFile, StringComparison.Ordinal);
        Assert.Contains("__gsharp_race_assign<byte>(ref s[t]", kernelFile, StringComparison.Ordinal);
        Assert.Contains("__gsharp_race_assign<int?>(ref s[t]", kernelFile,
            StringComparison.Ordinal);
        Assert.Contains("__gsharp_race_assign<long>(ref s[t]", kernelFile, StringComparison.Ordinal);
        Assert.Equal(6, Count(kernelFile, "__gsharp_race_assign<"));
    }

    // A reference parameter (out, in) is pinned and has the range of its one element; a scalar passed by value has none (the
    // launch holds a copy). The entry is asserted whole: the name alone also appears in the call of the kernel
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(null)]
    [InlineData("Stack")]
    public void Launcher_ReferenceScalarAndValueScalar_RegisterTheRangeOfTheReferenceOnly(string? barrierModel)
    {
        var kernelFile = GetKernelFile(barrierModel);
        const string Entry =
            "new((global::System.IntPtr)__gsharp_race_pin_0, (global::System.IntPtr)1 * sizeof(global::System.Int32), " +
            "sizeof(global::System.Int32), \"x\")";

        Assert.Contains(Entry, GetLauncherBody(kernelFile, "OutScalarKernel"), StringComparison.Ordinal);
        Assert.Contains(Entry, GetLauncherBody(kernelFile, "InScalarKernel"), StringComparison.Ordinal);

        var valueBody = GetLauncherBody(kernelFile, "ValueScalarKernel");
        Assert.DoesNotContain("sizeof(global::System.Int32), \"x\")", valueBody, StringComparison.Ordinal);
        Assert.Contains("\"a\")", valueBody, StringComparison.Ordinal);
    }

    // A user struct passed by ref, in or ref readonly is pinned and has the range of its one element, whichever of the three
    // it is: a launch that left one of them without a range would not see the writes to its fields
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(null, "RefStructKernel")]
    [InlineData(null, "InStructKernel")]
    [InlineData(null, "RefReadOnlyStructKernel")]
    [InlineData("Stack", "RefStructKernel")]
    [InlineData("Stack", "InStructKernel")]
    [InlineData("Stack", "RefReadOnlyStructKernel")]
    public void Launcher_UserStructByReference_RegistersTheRangeOfTheVariable(string? barrierModel, string kernel)
    {
        var body = GetLauncherBody(GetKernelFile(barrierModel), kernel);

        Assert.Contains("fixed (global::ManagedRaceRangeGeneratorCases.Cell* __gsharp_race_pin_0 = &c)", body,
            StringComparison.Ordinal);
        Assert.Contains("(global::System.IntPtr)1 * sizeof(global::ManagedRaceRangeGeneratorCases.Cell), " +
            "sizeof(global::ManagedRaceRangeGeneratorCases.Cell), \"c\")", body, StringComparison.Ordinal);
    }

    // An in parameter that may take the copy of its alias group refers into that copy, not into the caller's memory: both
    // paths leave it without a range and keep the range of the array
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(null)]
    [InlineData("Stack")]
    public void Launcher_InReferenceThatMayTakeTheGroupCopy_HasNoRange(string? barrierModel)
    {
        var body = GetLauncherBody(GetKernelFile(barrierModel), "InAliasKernel");

        // The stack row reaches the stack launch: the ranges follow the two flags of ManagedStackRunner.Run
        if (barrierModel is not null)
        {
            Assert.Contains("\"RangeKernels.InAliasKernel\", false, false, __gsharp_race_ranges, ", body,
                StringComparison.Ordinal);
        }

        Assert.DoesNotContain("sizeof(global::System.Int32), \"x\")", body, StringComparison.Ordinal);
        Assert.Contains("sizeof(global::System.Int32), \"a\")", body, StringComparison.Ordinal);
        Assert.Contains("sizeof(global::System.Int32), \"output\")", body, StringComparison.Ordinal);
    }

    // A stack form that cannot be generated stays on the state machine and is only listed, so a write report that was
    // left out of a stack form is a silent switch of the model: no kernel of this file may be listed for it
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void StackForm_EveryKernelOfTheFile_IsGenerated()
    {
        var sources = Run("Stack");

        var listed = sources.Where(static s => s.HintName == "GSharp.StateMachineFallbacks.g.cs")
            .Select(static s => s.SourceText)
            .ToArray();
        Assert.DoesNotContain(listed, static text => text.Contains("StackFormGenerationFailed", StringComparison.Ordinal));
    }

    // The control of the test above: the same hint and token do list a kernel whose stack form cannot be made, so the
    // test can fail when the form of a kernel of the race cases is not made
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void StackForm_KernelWithoutAForm_IsListedUnderTheHintAndTheToken()
    {
        var sources = Run("Stack", s_fallbackTree);

        var listed = Assert.Single(sources, static s => s.HintName == "GSharp.StateMachineFallbacks.g.cs");
        Assert.Contains("StackFormGenerationFailed", listed.SourceText, StringComparison.Ordinal);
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

    private static string GetKernelFile(string? barrierModel, string kernelClass = "RangeKernels",
        SyntaxTree? tree = null) =>
        Assert.Single(Run(barrierModel, tree ?? s_tree),
                s => s.HintName.EndsWith($"__{kernelClass}.g.cs", StringComparison.Ordinal))
            .SourceText;

    // The launcher method of the kernel, to the end of the file: the text after its name
    private static string GetLauncherBody(string kernelFile, string kernel)
    {
        var start = kernelFile.IndexOf("Launch" + kernel + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no launcher of {kernel}");
        var next = kernelFile.IndexOf("public static unsafe", start + 1, StringComparison.Ordinal);
        return next < 0 ? kernelFile[start..] : kernelFile[start..next];
    }

    private static (string HintName, string SourceText)[] Run(string? barrierModel, SyntaxTree? tree = null)
    {
        var compilation = CSharpCompilation.Create("ManagedRaceRangeCase")
            .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true))
            .AddReferences(RoslynTestUtility.BaseReferences)
            .AddSyntaxTrees(tree ?? s_tree);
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

        // A body the generator could not write is a comment and an #error in its file, whatever else the file holds
        Assert.DoesNotContain(result.GeneratedSources, static s =>
            s.SourceText.ToString().Contains("Internal Compiler Error", StringComparison.Ordinal));

        return result.GeneratedSources
            .OrderBy(static s => s.HintName, StringComparer.Ordinal)
            .Select(static s => (s.HintName, s.SourceText.ToString()))
            .ToArray();
    }
}
