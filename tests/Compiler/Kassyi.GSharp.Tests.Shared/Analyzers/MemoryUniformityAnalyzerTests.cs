#nullable enable
namespace Kassyi.GSharp.Tests.Shared.Analyzers;

/// <summary>
/// C9 (noclobber): an element of shared memory read with a uniform index is uniform only when no path from the last
/// barrier writes the same memory; a block barrier makes it the same within a block, a grid barrier within the grid,
/// and shared memory is never the same across blocks.
/// </summary>
[Category(TestCategory.Compiler)]
public class MemoryUniformityAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task MemoryWrittenSinceLastBarrier_ThreadVariantWrite_IsThreadVariant()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/MemoryUniformityKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ToList();

        // 45: written after the barrier. 60: a call that writes the array. 66: an atomic. 100: after a block barrier only,
        // for a grid barrier. 130: shared memory after a grid barrier. 171: an array of a struct argument written by the
        // callee. 246 / 249: a callee that some threads leave before its barrier (the call, and the read after it). 265 /
        // 280: a write and a read through a ref local. 295 / 309 / 323 / 338: a local that holds the array, a span or the
        // shared memory. 354: a write before Gpu.SyncGrid(body), read in its first statement. 385: a struct member that
        // writes its receiver's array. 406: a span receiver written by a BCL call in the callee. 421 / 441: an array
        // auto-property, directly and through a call. 459: a write through a ref-returning device function. 501: a callee
        // that writes its ref parameter after its barrier. 517: a callee that only waits at a block barrier, before a grid
        // barrier. 538: an array of a nested struct written by the callee. 553: an increment. 569: a deconstruction.
        // 604 / 625: an array of a struct argument written by a callee before its block barrier, read for a grid
        // barrier (directly and through a generic callee). 648: an array of a struct argument that the callee does not
        // name, after the callee writes through a ref local bound to a pointer.
        // Write, barrier, read (WriteBarrierReadKernel), an input never written (InputKernel), a read after a grid
        // barrier (GridBarrierKernel), a read after a callee that writes and then waits at a barrier
        // (CallThatSyncsKernel), after a reduction that starts with a barrier (ReduceKernel), after a helper that only
        // waits (BarrierHelperKernel), after a callee that writes its ref parameter and then waits
        // (RefWriteThenSyncKernel), a write and a read separated by a gap of Gpu.SyncGrid(body) (SyncGridGapKernel)
        // and an array of a struct argument that the callee does not write (OtherFieldThroughCallKernel) are not
        // reported
        var warning = GSharpDiagnostics.LaunchDependentDivergentBarrier.Id;
        Assert.Equal(
            [
                (warning, 45, 13, 45, 30),
                (warning, 60, 13, 60, 30),
                (warning, 66, 13, 66, 30),
                (warning, 100, 13, 100, 27),
                (warning, 130, 13, 130, 27),
                (warning, 171, 13, 171, 30),
                (warning, 246, 9, 246, 32),
                (warning, 249, 13, 249, 30),
                (warning, 265, 13, 265, 30),
                (warning, 280, 13, 280, 30),
                (warning, 295, 13, 295, 30),
                (warning, 309, 13, 309, 30),
                (warning, 323, 13, 323, 30),
                (warning, 338, 13, 338, 30),
                (warning, 354, 17, 354, 34),
                (warning, 385, 13, 385, 30),
                (warning, 406, 13, 406, 30),
                (warning, 421, 13, 421, 30),
                (warning, 441, 13, 441, 30),
                (warning, 459, 13, 459, 30),
                (warning, 501, 13, 501, 30),
                (warning, 517, 13, 517, 27),
                (warning, 538, 13, 538, 30),
                (warning, 553, 13, 553, 30),
                (warning, 569, 13, 569, 30),
                (warning, 604, 13, 604, 27),
                (warning, 625, 13, 625, 27),
                (warning, 648, 13, 648, 30)
            ],
            actual);
    }

    // A callee's summary keeps the memory of each field apart: a call that writes one array of a struct argument
    // before a block barrier leaves that array the same only within a block, and the other arrays as they were. The
    // line of the barrier GSH0083 is reported at, 0 when nothing is reported. A callee that writes through a ref local
    // bound to a pointer may write any array, so every field it does not name takes what it leaves in its fields
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("OtherFieldThroughCallKernel", 0, 27)]
    [InlineData("SameFieldThroughCallKernel", 604, 27)]
    [InlineData("GenericFieldThroughCallKernel", 625, 27)]
    [InlineData("PointerFieldThroughCallKernel", 648, 30)]
    public async Task FieldThroughCall_FieldTheCalleeWrites_IsTheOnlyOneReported(string kernel, int barrierLine,
        int barrierEndColumn)
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/MemoryUniformityKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Where(d => IsInMethod(d, kernel))
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .ToList();

        (string, int, int, int, int)[] expected = barrierLine == 0
            ? []
            : [(GSharpDiagnostics.LaunchDependentDivergentBarrier.Id, barrierLine, 13, barrierLine, barrierEndColumn)];
        Assert.Equal(expected, actual);
    }

    // The line of the barrier GSH0083 is reported at in each kernel, 0 when nothing is reported
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("ConditionalValueKernel", 28)]
    [InlineData("WithValueKernel", 41)]
    [InlineData("SwitchValueKernel", 58)]
    [InlineData("CompoundConditionalKernel", 71)]
    [InlineData("InitializerKernel", 85)]
    [InlineData("WithLocalKernel", 99)]
    [InlineData("BarrierBetweenKernel", 0)]
    [InlineData("PlainValueKernel", 130)]
    [InlineData("ConditionalAliasKernel", 145)]
    [InlineData("ElementFieldConditionalKernel", 164)]
    [InlineData("WithCopyKernel", 0)]
    [InlineData("InitAutoPropertyKernel", 210)]
    [InlineData("InitAccessorBodyKernel", 226)]
    [InlineData("RepeatedLocalFunctionKernel", 249)]
    [InlineData("RefConditionalStructKernel", 265)]
    [InlineData("InitializerGetterKernel", 288)]
    [InlineData("SpanConditionalValueKernel", 304)]
    [InlineData("SpanConditionalAliasKernel", 319)]
    public async Task FlowCapturedValues_WritesThroughCaptures_AreFollowed(string kernel, int barrierLine)
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/FlowCaptureWriteKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Where(d => IsInMethod(d, kernel))
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .ToList();

        (string, int, int, int, int)[] expected = barrierLine == 0
            ? []
            : [(GSharpDiagnostics.LaunchDependentDivergentBarrier.Id, barrierLine, 13, barrierLine, 30)];
        Assert.Equal(expected, actual);
    }

    // A ref local rebound in a loop to a ref conditional over itself: its capture and the local refer to each other, so
    // the resolution must visit each once. The loop-carried write is not reported (like the other forms that a loop
    // assigns), so this checks only that the analysis ends without an error
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task SelfReferencingCapture_RefLocalReboundInLoop_ResolvesWithoutError()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/FlowCaptureWriteKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var inKernel = diagnostics.Where(d => IsInMethod(d, "SelfReferencingCaptureKernel")).ToList();

        Assert.DoesNotContain(inKernel, static d => d.Severity == DiagnosticSeverity.Error);
    }

    private static bool IsInMethod(Diagnostic diagnostic, string method) =>
        diagnostic.Location.SourceTree?.GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
            .Any(m => m.Identifier.ValueText == method && m.Span.Contains(diagnostic.Location.SourceSpan)) == true;
}
