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
        // barrier (directly and through a generic callee). 648 / 677: an array of a struct argument that the callee
        // does not name, after the callee (or a callee of it) writes through a ref local bound to a pointer. 699: an
        // array that the callee writes through a property that computes it, read by the field behind the property. 720:
        // the same through a property with a backing field whose getter returns another field. 757 / 771 / 794: an
        // input that is only read, after a write through a pointer (in the method, in a callee, and in a callee that
        // then waits at a block barrier, before a grid barrier). 833 / 854: a write through a device function that
        // returns a reference into a pointer (in the method, and in a callee that also writes another field). 877 /
        // 900: a callee that assigns one field from another and writes through it (its parameter, and a local copy).
        // Write, barrier, read (WriteBarrierReadKernel), an input never written (InputKernel), a read after a grid
        // barrier (GridBarrierKernel), a read after a callee that writes and then waits at a barrier
        // (CallThatSyncsKernel), after a reduction that starts with a barrier (ReduceKernel), after a helper that only
        // waits (BarrierHelperKernel), after a callee that writes its ref parameter and then waits
        // (RefWriteThenSyncKernel), a write and a read separated by a gap of Gpu.SyncGrid(body) (SyncGridGapKernel)
        // and an array of a struct argument that the callee does not write (OtherFieldThroughCallKernel, also through a
        // property whose getter returns its own backing field: FieldGetterOtherFieldKernel), and an input read after a
        // callee that writes through a pointer and then waits at a grid barrier (PointerGridBarrierThenInputKernel) are
        // not reported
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
                (warning, 648, 13, 648, 30),
                (warning, 677, 13, 677, 30),
                (warning, 699, 13, 699, 27),
                (warning, 720, 13, 720, 30),
                (warning, 757, 13, 757, 30),
                (warning, 771, 13, 771, 30),
                (warning, 794, 13, 794, 27),
                (warning, 833, 13, 833, 30),
                (warning, 854, 13, 854, 30),
                (warning, 877, 13, 877, 30),
                (warning, 900, 13, 900, 30)
            ],
            actual);
    }

    // A callee that may make a field refer to the memory of another field leaves every field written. 59: a ref
    // parameter repointed by the callee. 81 / 180 / 205: a struct built from a field's array by a constructor, passed
    // straight to a writer, or built by a factory. 103: the struct rebuilt whole. 131 / 153 / 233: a callee of the
    // callee (a ref parameter, a member of the struct, a deconstruction through ref) repoints a field. 261: a field
    // passed by ref to a callee that assigns it. 379: a constructor of a struct without memory repoints the fields of
    // a ref argument. 407 / 429 / 444: the method whose callee aliases First to Second through ref (a device function,
    // a kernel), or that aliases them itself, then writes First and reads Second. 468: a member that repoints its
    // receiver, after which every field of the struct may alias in the kernel. 492 / 507: a callee returns the struct
    // with First repointed, assigned back to the parameter or to a new local. 524: a field passed by ref to a callee
    // that assigns it, in the kernel. A callee that writes First only
    // through a member of the struct (MemberWritesOneFieldKernel), a readonly member
    // (ReadonlyMemberWritesOneFieldKernel), a function that takes First by value (FieldPassedByValueKernel) or the
    // struct by ref (StructPassedByRefKernel) is not reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task FieldsThatMayAlias_CalleeWritesThroughOneField_EveryFieldIsWritten()
    {
        int[] lines = [59, 81, 103, 131, 153, 180, 205, 233, 261, 379, 407, 429, 444, 468, 492, 507, 524];
        Assert.Equal(ExpectedBarriers(lines), await GetBarrierDiagnosticsAsync("MemoryUniformityAliasKernels.cu.cs"));
    }

    // A member a callee calls may make a field refer to the memory of another field. 91: the caller reads a property
    // whose getter returns the field the callee writes. 120: a member reached through an interface constraint. 142: a
    // property setter. 164: a user-defined operator that returns a struct built from the operand's other field. 186: a
    // readonly getter that returns a copy with the fields swapped. 202 / 218: a setter that repoints a field, or
    // stores into another field than the one its getter returns, in the method that then writes First and reads
    // Second. A getter that returns its backing field in parentheses (ParenthesizedGetterKernel) is not reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task FieldsThatMayAlias_MemberRepointsAField_EveryFieldIsWritten()
    {
        int[] lines = [91, 120, 142, 164, 186, 202, 218];
        Assert.Equal(ExpectedBarriers(lines),
            await GetBarrierDiagnosticsAsync("MemoryUniformityAliasMemberKernels.cu.cs"));
    }

    // A callee that writes memory the analysis reaches through a pointer, a span or a tuple leaves every field it may
    // be written. 37 / 62 / 87: a write through a pointer element, through a field of a pointed-to struct returned by
    // reference, and through a pointer read from a ref parameter. 110 / 133: a span built over a pointer and over a
    // field's array. 155 / 180 / 201: a write through an integer converted to a pointer (an element, a dereference),
    // and through a reference returned into a pointer passed by in. 224 / 247: a span over an element passed by
    // reference (new Span<int>(ref a[0]), MemoryMarshal.CreateSpan). 269: a tuple holds a field's array. 291: a span
    // over a pointer is the only write. 318: a span over a field's array passed straight to a callee that writes it.
    // 341 / 363 / 387 / 410: a span over a conditional reference to an element of First or Second (new Span<int>,
    // MemoryMarshal.CreateSpan), with or without a write of First. 433 / 455: the same through a ref local bound to
    // the conditional reference, and over an element of a conditional reference to an array
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task FieldsReachedThroughPointersOrSpans_CalleeWritesThem_EveryFieldIsWritten()
    {
        int[] lines = [37, 62, 87, 110, 133, 155, 180, 201, 224, 247, 269, 291, 318, 341, 363, 387, 410, 433, 455];
        Assert.Equal(ExpectedBarriers(lines),
            await GetBarrierDiagnosticsAsync("MemoryUniformityAliasPointerKernels.cu.cs"));
    }

    private static List<(string Id, int StartLine, int StartColumn, int EndLine, int EndColumn)> ExpectedBarriers(
        int[] lines) =>
        lines.Select(static line => (GSharpDiagnostics.LaunchDependentDivergentBarrier.Id, line, 13, line, 30))
            .ToList();

    private static async Task<List<(string Id, int StartLine, int StartColumn, int EndLine, int EndColumn)>>
        GetBarrierDiagnosticsAsync(string file)
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/" + file, s_analyzer)
            .GetDiagnosticsAsync();
        return diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ToList();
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
