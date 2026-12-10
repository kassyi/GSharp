#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Tests.Shared.Differential;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// A failed C# check in the body of a <c>using</c> or in its <c>Dispose</c> disposes as C# runs <c>Dispose</c> in a
/// <c>finally</c>: each resource once, the last declared first, also when a jump leaves the <c>using</c>; a failure of
/// <c>Dispose</c> replaces the failure in flight; nothing after the failure runs. Runs
/// <see cref="UsingFailureKernels"/> on the managed and native paths (Tests.Cpu); CUDA does not dispose the resource
/// of a failing thread in a callee yet (#1770 (a failed C# check inside using skips Dispose on CUDA)): the cases that
/// fail in a device function run on the CPU paths only.
/// </summary>
/// <remarks>
/// The order lists the <c>Dispose</c> calls: <c>id</c> when one starts, <c>-id</c> when it ends. A failure of the
/// body is <see cref="InvalidOperationException"/>, of an initializer <see cref="ArgumentOutOfRangeException"/>, of a
/// <c>Dispose</c> with fail code 1 <see cref="ArgumentException"/> and with fail code 2
/// <see cref="ArgumentOutOfRangeException"/>.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
[Collection(TestCollections.DeviceExclusive)]
public class UsingFailureTests
{
    private const DiffPath CpuPaths = DiffPath.Managed | DiffPath.Native;

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 0, null, new[] { 1, -1 }, 1, 7)]
    [InlineData(1, 0, typeof(InvalidOperationException), new[] { 1, -1 }, 0, 0)]
    [InlineData(0, 1, typeof(ArgumentException), new[] { 1 }, 1, 0)]
    [InlineData(1, 1, typeof(ArgumentException), new[] { 1 }, 0, 0)]
    public void Single_BodyOrDisposeFails_DisposesOnceAndThrowsTheLastFailure(int bodyFail, int disposeFail,
        Type? exception, int[] order, int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) => UsingFailureKernels.LaunchSingleKernel(
                buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                bodyFail: bodyFail,
                disposeFail: disposeFail));

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 0, 0, null, new[] { 2, -2, 1, -1 }, 1, 7, 5)]
    [InlineData(1, 0, 0, typeof(InvalidOperationException), new[] { 2, -2, 1, -1 }, 0, 0, 0)]
    [InlineData(1, 0, 2, typeof(ArgumentOutOfRangeException), new[] { 2, 1, -1 }, 0, 0, 0)]
    [InlineData(1, 1, 2, typeof(ArgumentException), new[] { 2, 1 }, 0, 0, 0)]
    [InlineData(0, 0, 2, typeof(ArgumentOutOfRangeException), new[] { 2, 1, -1 }, 1, 0, 0)]
    [InlineData(0, 1, 2, typeof(ArgumentException), new[] { 2, 1 }, 1, 0, 0)]
    public void Nested_BodyOrDisposeFails_DisposesInnerFirstAndThrowsTheLastFailure(int bodyFail, int failA, int failB,
        Type? exception, int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchNestedKernel(
                buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                bodyFail: bodyFail,
                failA: failA,
                failB: failB));

    // outs[0] is the value the device function returned
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false, 0, 0, 0, null, new[] { 2, -2, 1, -1 }, 25)]
    [InlineData(true, 0, 0, 0, null, new[] { 1, -1 }, 15)]
    [InlineData(false, 1, 0, 0, typeof(InvalidOperationException), new[] { 2, -2, 1, -1 }, 0)]
    [InlineData(false, 0, 0, 2, typeof(ArgumentOutOfRangeException), new[] { 2, 1, -1 }, 0)]
    [InlineData(true, 0, 1, 0, typeof(ArgumentException), new[] { 1 }, 0)]
    [InlineData(false, 0, 1, 2, typeof(ArgumentException), new[] { 2, 1 }, 0)]
    public void Return_LeavesUsingDeclarations_DisposesEachOnceThenReturnsTheValue(bool early, int bodyFail,
        int failA, int failB, Type? exception, int[] order, int returned) =>
        AssertUsing(exception, order, [returned, 0, 0],
            (log, source, outs) =>
                UsingFailureKernels.LaunchReturnKernel(
                    buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                    options: new UsingReturnFailureOptions
                    {
                        Value = 5,
                        ReturnEarly = early,
                        BodyFail = bodyFail,
                        OuterDisposeFail = failA,
                        InnerDisposeFail = failB,
                    }));

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(1, 3, -1, -1, null, new[] { 1, -1, 2, -2, 3, -3, 4, -4 }, 2, 7)]
    [InlineData(-1, -1, 2, -1, typeof(InvalidOperationException), new[] { 1, -1, 2, -2, 3, -3 }, 1, 0)]
    [InlineData(1, -1, -1, 1, typeof(ArgumentException), new[] { 1, -1, 2 }, 0, 0)]
    [InlineData(-1, 2, -1, 2, typeof(ArgumentException), new[] { 1, -1, 2, -2, 3 }, 1, 0)]
    [InlineData(-1, -1, -1, 0, typeof(ArgumentException), new[] { 1 }, 0, 0)]
    public void Loop_ContinueBreakOrFailure_DisposesEachPassOnce(int skip, int stop, int failAt, int disposeFailAt,
        Type? exception, int[] order, int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) =>
                UsingFailureKernels.LaunchLoopKernel(
                    buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                    options: new UsingLoopFailureOptions
                    {
                        Iterations = 5,
                        SkipIndex = skip,
                        StopIndex = stop,
                        BodyFailIndex = failAt,
                        DisposeFailIndex = disposeFailAt,
                    }));

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 0, 0, 0, null, new[] { 2, -2, 1, -1 }, 1, 7)]
    [InlineData(4, 0, 0, 0, typeof(ArgumentOutOfRangeException), new[] { 1, -1 }, 0, 0)]
    [InlineData(0, 1, 0, 0, typeof(InvalidOperationException), new[] { 2, -2, 1, -1 }, 0, 0)]
    [InlineData(0, 1, 0, 2, typeof(ArgumentOutOfRangeException), new[] { 2, 1, -1 }, 0, 0)]
    public void Declarators_LaterInitializerOrBodyFails_DisposesTheDeclaredResources(int initFailB, int bodyFail,
        int failA, int failB, Type? exception, int[] order, int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) =>
                UsingFailureKernels.LaunchDeclaratorsKernel(
                    buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                    options: new UsingDeclaratorsFailureOptions
                    {
                        SecondInitFail = initFailB,
                        BodyFail = bodyFail,
                        FirstDisposeFail = failA,
                        SecondDisposeFail = failB,
                    }));

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 4, -4 }, 1, 7)]
    [InlineData(1, typeof(InvalidOperationException), new[] { 4, -4 }, 0, 0)]
    public void Expression_BodyFails_DisposesTheCopy(int bodyFail, Type? exception, int[] order, int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) => UsingFailureKernels.LaunchExpressionKernel(log, source, outs, bodyFail));

    // A using declaration under a label, reached by a forward goto
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 0, null, new[] { 11, -11 }, 11, 7)]
    [InlineData(2, 0, null, new[] { 1, -1 }, 1, 7)]
    [InlineData(1, 0, typeof(InvalidOperationException), new[] { 11, -11 }, 0, 0)]
    [InlineData(0, 1, typeof(ArgumentException), new[] { 11 }, 11, 7)]
    [InlineData(1, 1, typeof(ArgumentException), new[] { 11 }, 0, 0)]
    public void LabeledDeclaration_BodyOrDisposeFails_DisposesOnceWithoutEndingTheProcess(int bodyFail,
        int disposeFail, Type? exception, int[] order, int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) =>
                UsingFailureKernels.LaunchLabeledDeclarationKernel(
                    buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                    bodyFail: bodyFail,
                    disposeFail: disposeFail));

    // goto case, goto default and break out of a using in a switch section
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 0, 0, null, new[] { 1, -1 }, 20, 7)]
    [InlineData(1, 0, 0, null, new[] { 2, -2 }, 52, 7)]
    [InlineData(3, 0, 0, null, new[] { 3, -3 }, 3, 7)]
    [InlineData(0, 0, 1, typeof(ArgumentException), new[] { 1 }, 0, 0)]
    [InlineData(0, 1, 1, typeof(ArgumentException), new[] { 1 }, 0, 0)]
    [InlineData(1, 0, 1, typeof(ArgumentException), new[] { 2 }, 2, 0)]
    public void Switch_GotoCaseOrBreakLeavesUsing_DisposesBeforeTheJump(int mode, int bodyFail, int disposeFail,
        Type? exception, int[] order, int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) =>
                UsingFailureKernels.LaunchSwitchKernel(
                    buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                    mode: mode,
                    bodyFail: bodyFail,
                    disposeFail: disposeFail));

    // continue (from a switch inside the body) and break leave two nested usings in a loop
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(2, -1, null, new[] { 20, -20, 10, -10, 21, -21, 11, -11, 22, -22, 12, -12 }, 1, 7, 1)]
    [InlineData(-1, -1, null,
        new[] { 20, -20, 10, -10, 21, -21, 11, -11, 22, -22, 12, -12, 23, -23, 13, -13 }, 8, 7, 3)]
    [InlineData(2, 1, typeof(ArgumentException), new[] { 20, -20, 10, -10, 21, 11, -11 }, 1, 0, 1)]
    [InlineData(2, 2, typeof(ArgumentException),
        new[] { 20, -20, 10, -10, 21, -21, 11, -11, 22, 12, -12 }, 1, 0, 1)]
    public void NestedLoop_BreakOrContinueLeavesTwoUsings_DisposesBoth(int stop, int disposeFailAt, Type? exception,
        int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) =>
                UsingFailureKernels.LaunchNestedLoopKernel(
                    buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                    n: 4,
                    stop: stop,
                    disposeFailAt: disposeFailAt));

    // gotos out of two usings, two of them to the same label, one backwards
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 0, null, new[] { 11, -11, 1, -1, 12, -12, 2, -2 }, 101, 7)]
    [InlineData(1, 0, null, new[] { 11, -11, 1, -1, 12, -12, 2, -2 }, 0, 7)]
    [InlineData(3, 0, null, new[] { 11, -11, 1, -1, 12, -12, 2, -2 }, 1, 7)]
    [InlineData(0, 1, typeof(ArgumentException), new[] { 11, 1, -1 }, 0, 0)]
    public void Goto_LeavesTwoUsings_DisposesBothBeforeTheLabel(int mode, int disposeFail, Type? exception,
        int[] order, int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) => UsingFailureKernels.LaunchGotoKernel(
                buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                mode: mode,
                disposeFail: disposeFail));

    // A by-ref return out of a using declaration: the reference is kept while the resource is disposed
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 0, null, new[] { 1, -1 }, 42, 0)]
    [InlineData(1, 0, null, new[] { 1, -1 }, 0, 42)]
    [InlineData(1, 1, typeof(ArgumentException), new[] { 1 }, 0, 0)]
    public void RefReturn_LeavesUsing_WritesThroughTheKeptReference(int index, int disposeFail, Type? exception,
        int[] order, int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) => UsingFailureKernels.LaunchRefReturnKernel(
                buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                index: index,
                disposeFail: disposeFail));

    // A block lambda that returns a value out of its own using, called in the body of another using
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 5, -5, 1, -1 }, 10, 7)]
    [InlineData(1, null, new[] { 5, -5, 1, -1 }, 1, 0)]
    [InlineData(2, null, new[] { 5, -5, 1, -1 }, 3, 7)]
    public void Lambda_ReturnsValueOutOfItsUsing_DisposesBothResources(int mode, Type? exception, int[] order,
        int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) => UsingFailureKernels.LaunchLambdaKernel(
                buffers: new UsingFailureBuffers { Log = log, Source = source, Results = outs },
                mode: mode,
                disposeFail: 0));

    // A check that the kernel's own code makes in the body (no callee): runs on CUDA as well
    private const DiffPath AllPaths = DiffPath.Managed | DiffPath.Native | DiffPath.Cuda;

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 1, -1 }, 5, 9, 3)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 1, -1 }, 0, 0, 0)]
    public void SwitchInBody_NoArmMatches_DisposesTheResourceBeforeTheThreadEnds(int mode, Type? exception,
        int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchSwitchInBodyKernel(log, source, outs, mode), AllPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 3, -3, 2, -2, 1, -1 }, 5, 9, 3)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 3, -3, 2, -2, 1, -1 }, 0, 0, 0)]
    public void SwitchUnderNested_NoArmMatches_DisposesEveryResourceInnerFirst(int mode, Type? exception,
        int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchSwitchUnderNestedKernel(log, source, outs, mode),
            AllPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 1, -1 }, 4, 0)]
    public void SwitchAfterUsing_NoArmMatches_DoesNotDisposeAgain(int mode, Type? exception, int[] order, int out0,
        int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) => UsingFailureKernels.LaunchSwitchAfterUsingKernel(log, source, outs, mode),
            AllPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, typeof(InvalidOperationException), new[] { 1, -1 }, 0, 0)]
    [InlineData(1, typeof(InvalidOperationException), new[] { 1, -1 }, 0, 0)]
    [InlineData(2, typeof(InvalidOperationException), new[] { 1, -1 }, 0, 0)]
    [InlineData(3, typeof(InvalidOperationException), new[] { 1, -1 }, 0, 0)]
    [InlineData(4, null, new[] { 1, -1 }, 3, 9)]
    public void Linq_TerminalFailsInBody_DisposesTheResourceBeforeTheThreadEnds(int mode, Type? exception,
        int[] order, int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, exception is null ? 3 : 0],
            (log, source, outs) => UsingFailureKernels.LaunchLinqKernel(log, source, outs, mode), AllPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 1, -1, 2, -2 }, 4, 5, 3)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 1, -1, 2, -2 }, 4, 0, 0)]
    public void BlockScope_UsingDeclarationInAnEndedBlock_DoesNotLeakItsGuardIntoLaterChecks(int mode,
        Type? exception, int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchBlockScopeKernel(log, source, outs, mode), AllPaths);

    // Only the odd threads fail: every thread disposes both its resources once, and the launch throws
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Partial_OddThreadsFail_EveryThreadDisposesItsResourcesOnce()
    {
        var selected = DiffPaths.Available.Where(p => (p.Path & AllPaths) != 0).ToArray();
        Skip.If(selected.Length == 0, "No path of this build runs this launch");
        foreach (var path in selected)
        {
            path.Preflight?.Invoke();
            var counts = new int[8];
            var outs = new int[4];
            var thrown = Record.Exception(
                () => path.Run(() => UsingFailureKernels.LaunchPartialKernel(counts, outs, blockDimX: 4)));
            Assert.True(thrown is SwitchExpressionException,
                $"{path.Name}: expected SwitchExpressionException, got {thrown?.GetType().Name ?? "none"}");
            Assert.True(new[] { 1, 1, 1, 1, 1, 1, 1, 1 }.SequenceEqual(counts),
                $"{path.Name}: expected every resource disposed once, got [{string.Join(", ", counts)}]");
            Assert.True(new[] { 10, 0, 12, 0 }.SequenceEqual(outs),
                $"{path.Name}: expected outs [10, 0, 12, 0], got [{string.Join(", ", outs)}]");
        }
    }

    // The checks that Prelude helpers make inside an expression (a divisor, Math.Abs of the minimum, a null array): C#
    // disposes the resources of the using around them, and the CUDA build does not yet: a check inside an expression
    // cannot leave the function by a goto, and a check hoisted out of its statement would change the order of
    // evaluation.
    // The expected values stay those of C#, so the CUDA path is left out until the checks are written at the place of
    // the statement (#915 (GSH0038 rejects every try statement; support try/finally, give catch its own reason, and
    // trap on throw))
    private const DiffPath StatementCheckPaths = CpuPaths;

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(1, typeof(DivideByZeroException), new[] { 1, -1 }, 0, 0, 0)]
    public void DivideInBody_DivisorIsZero_DisposesTheResourceBeforeTheThreadEnds(int mode, Type? exception,
        int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchDivideInBodyKernel(log, source, outs, mode),
            StatementCheckPaths);

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, null, new[] { 1, -1 }, 10, 9, 3)]
    public void DivideInBody_DivisorIsOne_RunsTheBodyAndDisposesOnce(int mode, Type? exception, int[] order,
        int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchDivideInBodyKernel(log, source, outs, mode),
            AllPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 1, -1 }, 7, 9, 3)]
    [InlineData(1, typeof(OverflowException), new[] { 1, -1 }, 0, 0, 0)]
    public void AbsInBody_MinValue_DisposesTheResourceBeforeTheThreadEnds(int mode, Type? exception, int[] order,
        int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchAbsInBodyKernel(log, source, outs, mode),
            StatementCheckPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 1, -1 }, 3, 9, 3)]
    [InlineData(1, typeof(NullReferenceException), new[] { 1, -1 }, 0, 0, 0)]
    public void NullArrayInBody_ReadsNull_DisposesTheResourceBeforeTheThreadEnds(int mode, Type? exception,
        int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchNullArrayInBodyKernel(log, source, outs, mode),
            StatementCheckPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 2, -2, 1, -1 }, 10, 9, 3)]
    [InlineData(1, typeof(DivideByZeroException), new[] { 2, -2, 1, -1 }, 0, 0, 0)]
    public void DivideUnderNested_DivisorIsZero_DisposesEveryResourceInnerFirst(int mode, Type? exception,
        int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchDivideUnderNestedKernel(log, source, outs, mode),
            StatementCheckPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 10, -10, 1, -1 }, 4, 9)]
    [InlineData(1, typeof(DivideByZeroException), new[] { 1, -1 }, 0, 0)]
    public void DivideInSecondDeclarator_DivisorIsZero_DisposesOnlyTheFirst(int mode, Type? exception, int[] order,
        int out0, int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) => UsingFailureKernels.LaunchDivideInSecondDeclaratorKernel(log, source, outs, mode),
            StatementCheckPaths);

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, null, new[] { 1, -1 }, 4, 10)]
    [InlineData(1, typeof(DivideByZeroException), new[] { 1, -1 }, 4, 0)]
    public void DivideAfterUsing_DivisorIsZero_DoesNotDisposeAgain(int mode, Type? exception, int[] order, int out0,
        int out1) =>
        AssertUsing(exception, order, [out0, out1, 0],
            (log, source, outs) => UsingFailureKernels.LaunchDivideAfterUsingKernel(log, source, outs, mode),
            AllPaths);

    // A Dispose that fails while the thread disposes after a failed check: its failure is the one the launch throws
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(2, 1, typeof(ArgumentException), new[] { 1 })]
    [InlineData(2, 0, typeof(SwitchExpressionException), new[] { 1, -1 })]
    public void SwitchInBody_DisposeFails_ThrowsTheDisposeFailure(int mode, int disposeFail, Type? exception,
        int[] order) =>
        AssertUsing(exception, order, [0, 0, 0],
            (log, source, outs) =>
                UsingFailureKernels.LaunchSwitchInBodyDisposeFailsKernel(log, source, outs, mode, disposeFail),
            AllPaths);

    // The failure inside a lambda that the compiler calls in the scope that holds it
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 1, -1 }, 10, 9, 3)]
    [InlineData(1, typeof(DivideByZeroException), new[] { 1, -1 }, 0, 0, 0)]
    public void LambdaCalledInItsOwnUsing_DivideFails_DisposesTheResource(int mode, Type? exception, int[] order,
        int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchLambdaInOwnUsingKernel(log, source, outs, mode),
            StatementCheckPaths);

    // The compiler does not see the call of a lambda that a device function calls: it disposes the resource around the
    // expression that passes the lambda, which is where the call happens
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 1, -1 }, 10, 9, 3)]
    [InlineData(1, typeof(DivideByZeroException), new[] { 1, -1 }, 0, 0, 0)]
    public void LambdaRunByLibrary_DivideFails_DisposesTheResourceAroundTheCall(int mode, Type? exception,
        int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) =>
                UsingFailureKernels.LaunchLambdaRunByLibraryKernel(log, source, outs, mode),
            StatementCheckPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 1, -1 }, 10, 9, 3)]
    [InlineData(1, typeof(DivideByZeroException), new[] { 1, -1 }, 0, 0, 0)]
    public void LambdaStoredRunByLibrary_DivideFails_DisposesTheResourceAroundTheCall(int mode, Type? exception,
        int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchLambdaStoredRunByLibraryKernel(log, source, outs, mode),
            StatementCheckPaths);

    // The same lambdas with a failure that the CUDA build disposes for: a switch expression with no matching arm
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 1, -1 }, 5, 9, 3)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 1, -1 }, 0, 0, 0)]
    public void LambdaSwitchInOwnUsing_NoArm_DisposesTheResource(int mode, Type? exception, int[] order, int out0,
        int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) => UsingFailureKernels.LaunchLambdaSwitchInOwnUsingKernel(log, source, outs, mode),
            AllPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 1, -1 }, 5, 9, 3)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 1, -1 }, 0, 0, 0)]
    public void LambdaSwitchRunByLibrary_NoArm_DisposesTheResourceAroundTheCall(int mode, Type? exception,
        int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) =>
                UsingFailureKernels.LaunchLambdaSwitchRunByLibraryKernel(log, source, outs, mode),
            AllPaths);

    // The call of a lambda in a deeper using disposes the resources around the call, the inner one first. The call
    // chain that tells the lambda's body which ones those are is PR-X2b's (#1770): until then the CUDA path is left out
    // here and has the tests below
    private const DiffPath CallerChainPaths = CpuPaths;

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 2, -2, 1, -1 }, 5, 9, 3)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 2, -2, 1, -1 }, 0, 0, 0)]
    public void LambdaCalledUnderDeeperUsing_SwitchFails_DisposesTheCallersResourcesInnerFirst(int mode,
        Type? exception, int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) =>
                UsingFailureKernels.LaunchLambdaUnderDeeperUsingKernel(log, source, outs, mode),
            CallerChainPaths);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, null, new[] { 3, -3, 2, -2, 1, -1 }, 5, 9, 3)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 3, -3, 2, -2, 1, -1 }, 0, 0, 0)]
    public void LambdaWithOwnUsingCalledUnderDeeperUsing_SwitchFails_DisposesEveryResourceInnerFirst(int mode,
        Type? exception, int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) =>
                UsingFailureKernels.LaunchLambdaOwnUsingUnderDeeperUsingKernel(log, source, outs, mode),
            CallerChainPaths);

    // [WHY] What the CUDA build disposes until PR-X2b passes the call's resources to the lambda: the resources of the
    // lambda itself and those around its definition, which C# disposes too, in C#'s order; the resource of the deeper
    // using around the call is left out. A lambda never disposes less than this
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 1, -1 }, 0, 0, 0)]
    public void Cuda_LambdaCalledUnderDeeperUsing_SwitchFails_DisposesTheResourceAroundTheDefinition(int mode,
        Type? exception, int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) =>
                UsingFailureKernels.LaunchLambdaUnderDeeperUsingKernel(log, source, outs, mode),
            DiffPath.Cuda);

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(2, typeof(SwitchExpressionException), new[] { 3, -3, 1, -1 }, 0, 0, 0)]
    public void Cuda_LambdaWithOwnUsingCalledUnderDeeperUsing_SwitchFails_DisposesItsOwnAndTheDefinitionResources(
        int mode, Type? exception, int[] order, int out0, int out1, int out2) =>
        AssertUsing(exception, order, [out0, out1, out2],
            (log, source, outs) =>
                UsingFailureKernels.LaunchLambdaOwnUsingUnderDeeperUsingKernel(log, source, outs, mode),
            DiffPath.Cuda);

    // Runs the launch on each CPU path of this build and checks the exception, the Dispose order and outs
    private static void AssertUsing(Type? exception, int[] order, int[] outs, Action<int[], int[], int[]> launch,
        DiffPath paths = CpuPaths)
    {
        var selected = DiffPaths.Available.Where(p => (p.Path & paths) != 0).ToArray();
        Skip.If(selected.Length == 0, "No path of this build runs this launch");
        foreach (var path in selected)
        {
            path.Preflight?.Invoke();
            var log = new int[32];
            int[] source = [3, 1, 2];
            var actualOuts = new int[3];
            var thrown = Record.Exception(() => path.Run(() => launch(log, source, actualOuts)));
            Assert.True(thrown?.GetType() == exception,
                $"{path.Name}: expected {exception?.Name ?? "no exception"}, got {thrown?.GetType().Name ?? "none"}: " +
                thrown?.Message);
            var actualOrder = log.Skip(1).Take(log[0]).ToArray();
            Assert.True(order.SequenceEqual(actualOrder),
                $"{path.Name}: expected the order [{string.Join(", ", order)}], " +
                $"got [{string.Join(", ", actualOrder)}]");
            Assert.True(outs.SequenceEqual(actualOuts),
                $"{path.Name}: expected outs [{string.Join(", ", outs)}], " +
                $"got [{string.Join(", ", actualOuts)}]");
        }
    }
}
