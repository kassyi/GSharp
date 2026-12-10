#nullable enable
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Classifying;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Splitting;
using Kassyi.GSharp.Compiler.Ir.Statements;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies the split plan of the IR for a location that a call, a property or an indexer selects, and for a span that
/// a call makes (#991): C# selects them before the operands that come after them, and a stack keeps the reference or
/// the span across the split, where the frame of the state machine cannot.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrReferenceOrderPlanTests
{
    private const string Cases = "Ir/IrReferenceOrderCases.cs";

    // The kernels whose statement the Stack plan keeps (the one that holds a split in its location falls back)
    private static readonly string[] Kernels =
    [
        "RefCallTarget", "RefCallFieldTarget", "RefCallFieldArgument", "RefCallCompoundTarget",
        "InlineArrayElementArgument", "RefPropertyArgument", "RefIndexerArgument", "RefReadOnlyCallArgument",
        "RefCallTargetInABranch", "SpanReceiverOfASplitArgument", "SpanIndexWritesReceiver", "RefCallReceiver",
        "RefCallInArgument", "SpanIndexReassignsSpan", "SpanReceiverReassignedByArgument",
        "RefArgumentAfterACompoundStore", "RefLocalSpanReceiverReassignedByArgument", "RefLocalSpanReceiverWrittenByArgument"
    ];

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("RefCallTarget",
        "ref[TargetPart](GetSlot(values, log, i)) cond{split(Right(log, i))}")]
    [InlineData("RefCallFieldTarget",
        "ref[TargetPart](GetHolder(holders, log, t)) split(ReduceLog(log, t))")]
    [InlineData("RefCallFieldArgument",
        "ref[SplitArgument](GetHolder(holders, log, t)) spill[SplitArgument](LogValue(log, t)) " +
        "split(AddAfterBarrier(ref GetHolder(holders, log, t).X, LogValue(log, t)))")]
    [InlineData("RefCallCompoundTarget",
        "ref[TargetPart](GetSlotInt(values, log, i)) spill[CompoundRead](GetSlotInt(values, log, i)) " +
        "split(ReduceLog(log, i)) store(GetSlotInt(values, log, i) += ReduceLog(log, i))")]
    [InlineData("RefArgumentAfterACompoundStore",
        "ref[TargetPart](GetSlotInt(values, log, i)) spill[CompoundRead](GetSlotInt(values, log, i)) " +
        "split(ReduceLog(log, i)) store(GetSlotInt(values, log, i) += ReduceLog(log, i)) " +
        "spill[SplitArgument](GetSlotInt(values, log, i) += ReduceLog(log, i)) " +
        "ref[SplitArgument](GetSlotInt(values, log, i + 1)) split(SuspendValue(i)) " +
        "split(AddMiddle(GetSlotInt(values, log, i) += ReduceLog(log, i), " +
        "ref GetSlotInt(values, log, i + 1), SuspendValue(i)))")]
    [InlineData("InlineArrayElementArgument",
        "ref[SplitArgument](SelectInlineHolder(holders, j).Buffer[0]) spill[SplitArgument](j++) " +
        "split(AddAfterBarrier(ref SelectInlineHolder(holders, j).Buffer[0], j++))")]
    [InlineData("RefPropertyArgument",
        "ref[SplitArgument](holder.Current) spill[SplitArgument](holder.Index++) " +
        "split(AddAfterBarrier(ref holder.Current, holder.Index++))")]
    [InlineData("RefIndexerArgument",
        "ref[SplitArgument](holder[holder.Index]) spill[SplitArgument](holder.Index++) " +
        "split(AddAfterBarrier(ref holder[holder.Index], holder.Index++))")]
    [InlineData("RefCallTargetInABranch",
        "ref[TargetPart](GetSlot(values, log, i)) cond{split(Right(log, i))}")]
    [InlineData("RefCallReceiver",
        "ref[TargetPart](GetCounter(counters, log, t)) split(ReduceLog(log, t))")]
    [InlineData("RefCallInArgument",
        "ref[SplitArgument](GetSlotInt(values, log, i)) spill[SplitArgument](LogValue(log, i)) " +
        "split(ReadInAfterBarrier(GetSlotInt(values, log, i), LogValue(log, i), result))")]
    public void Plan_ReferenceSelectedBeforeASplitOnTheStack_IsKeptAsAReference(string kernel, string expected)
    {
        Assert.Equal(expected, PrintLast(kernel, IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_RefReadOnlyCallOnTheStack_IsKeptAsAReference()
    {
        Assert.Equal(
            "ref[SplitArgument](GetReadOnlySlot(values, log, i)) spill[SplitArgument](LogValue(log, i)) " +
            "split(ReadInAfterBarrier(in GetReadOnlySlot(values, log, i), LogValue(log, i), result))",
            PrintLast("RefReadOnlyCallArgument", IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Plan_SpanMadeByACallOnTheStack_IsEvaluatedBeforeTheSplitArgument()
    {
        Assert.Equal(
            "spill[EarlierOperand](data.AsSpan(Bump(ref log))) " +
            "split(Warp.ShuffleSync(0xFFFFFFFFu, log, 0))",
            PrintLast("SpanReceiverOfASplitArgument", IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_SpanElementWhoseIndexWritesTheSpanSource_MakesTheSpanBeforeTheIndex()
    {
        Assert.Equal(
            "spill[TargetPart](result.AsSpan(t - log)) spill[TargetPart](Bump(ref log) - 1) " +
            "check(result.AsSpan(t - log)[Bump(ref log) - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, log, 0))",
            PrintLast("SpanIndexWritesReceiver", IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_SpanElementWhoseIndexReassignsTheSpanVariable_KeepsTheVariableInPlace()
    {
        Assert.Equal(
            "spill[TargetPart]((s = log.AsSpan(t, 1)).Length - 1) " +
            "check(s[(s = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))",
            PrintLast("SpanIndexReassignsSpan", IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_SpanVariableReceiverWhoseArgumentReassignsIt_KeepsTheVariableInPlace()
    {
        Assert.Equal("spill[LeftOperand]((s = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))",
            PrintLast("SpanReceiverReassignedByArgument", IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_RefLocalSpanReceiverThatAnArgumentRebinds_SelectsTheReferenceFirst()
    {
        Assert.Equal("ref[EarlierOperand](r) spill[LeftOperand]((r = ref s2).Length) " +
            "split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))",
            PrintLast("RefLocalSpanReceiverReassignedByArgument", IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_RefLocalSpanReceiverWhoseSpanAnArgumentAssigns_SelectsTheReferenceFirst()
    {
        Assert.Equal("ref[EarlierOperand](r) spill[LeftOperand]((s = log.AsSpan(t, 1)).Length) " +
            "split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))",
            PrintLast("RefLocalSpanReceiverWrittenByArgument", IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Verify_ReferenceDeclaredBeforeTheCompoundStore_ReportsR5()
    {
        var compilation = IrTestCases.Compile(Cases);
        var method = IrTestCases.Build(Cases, "IrReferenceOrderCases.Cases", "RefArgumentAfterACompoundStore");
        var plan = IrSpillPlanner.Plan(IrClassifier.Classify(method, compilation), compilation, IrSpillForm.Stack)
            .Statements[^1];
        Assert.Equal(IrSpillFallback.None, plan.Fallback);
        Assert.True(IrSpillRewriter.Apply(plan).TryGetLowered(out var lowered));
        var later = lowered.Temporaries.Last(static t => t.Kind == IrTemporaryKind.Reference).Variable;
        var declaration = lowered.Statements.Single(s => s is IrLocalDeclaration d && d.Variable == later);
        var moved = lowered.Statements.Remove(declaration).Insert(0, declaration);

        var violations = IrLoweredInvariants.Verify(plan, new IrLoweredStatement(lowered.Original, moved,
            lowered.Temporaries, lowered.Remaining), compilation);

        Assert.Contains(violations, static v => v.StartsWith("R5", StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Verify_EveryStackPlanOfTheCases_KeepsTheInvariants()
    {
        var compilation = IrTestCases.Compile(Cases);
        var violations = new List<string>();
        var applied = 0;
        foreach (var kernel in Kernels)
        {
            var method = IrTestCases.Build(Cases, "IrReferenceOrderCases.Cases", kernel);
            var plan = IrSpillPlanner.Plan(IrClassifier.Classify(method, compilation), compilation, IrSpillForm.Stack);
            foreach (var statement in plan.Statements.Where(static s => s.Fallback == IrSpillFallback.None))
            {
                if (IrSpillRewriter.Apply(statement).TryGetLowered(out var lowered))
                {
                    applied++;
                    violations.AddRange(IrLoweredInvariants.Verify(statement, lowered, compilation)
                        .Select(v => kernel + ": " + v));
                }
            }
        }

        Assert.True(applied >= 12, $"Only {applied} statements applied.");
        Assert.Empty(violations);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("RefCallTarget", "LocationNotRebuildable")]
    [InlineData("RefCallFieldTarget", "LocationNotRebuildable")]
    [InlineData("RefCallFieldArgument", "LocationNotRebuildable")]
    [InlineData("RefCallCompoundTarget", "LocationNotRebuildable")]
    [InlineData("InlineArrayElementArgument", "LocationNotRebuildable")]
    [InlineData("RefPropertyArgument", "LocationNotRebuildable")]
    [InlineData("RefIndexerArgument", "LocationNotRebuildable")]
    [InlineData("RefReadOnlyCallArgument", "LocationNotRebuildable")]
    [InlineData("RefCallTargetInABranch", "LocationNotRebuildable")]
    [InlineData("RefCallReceiver", "LocationNotRebuildable")]
    [InlineData("RefCallInArgument", "LocationNotRebuildable")]
    [InlineData("SpanReceiverOfASplitArgument", "RefLikeOperand")]
    public void Plan_ReferenceOrSpanOnTheFrame_LeavesTheStatementToTheSyntaxPasses(string kernel, string expected)
    {
        var last = Plan(kernel, IrSpillForm.Frame).Statements[^1];

        Assert.Equal(Enum.Parse<IrSpillFallback>(expected), last.Fallback);
        Assert.Empty(last.Steps);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Frame")]
    [InlineData("Stack")]
    public void Plan_LocationThatHoldsASplit_LeavesTheStatementToTheSyntaxPasses(string form)
    {
        var last = Plan("RefCallHoldsASplit", Enum.Parse<IrSpillForm>(form)).Statements[^1];

        Assert.Equal(IrSpillFallback.LocationNotRebuildable, last.Fallback);
        Assert.Empty(last.Steps);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Cases_Compile_WithoutErrors()
    {
        var errors = IrTestCases.Compile(Cases)
            .GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())
            .ToArray();

        Assert.Empty(errors);
    }

    private static IrSpillPlan Plan(string kernel, IrSpillForm form)
    {
        var compilation = IrTestCases.Compile(Cases);
        var method = IrTestCases.Build(Cases, "IrReferenceOrderCases.Cases", kernel);
        return IrSpillPlanner.Plan(IrClassifier.Classify(method, compilation), compilation, form);
    }

    private static string PrintLast(string kernel, IrSpillForm form)
    {
        var last = Plan(kernel, form).Statements[^1];
        Assert.Equal(IrSpillFallback.None, last.Fallback);
        return Print(last.Steps);
    }

    // spill[<role>](<source>), ref[<role>](<source>), split(<source>), check(<source>), store(<source>),
    // cond{<branch>|<branch>}
    private static string Print(IEnumerable<IrSpillStep> steps) =>
        string.Join(" ", steps.Select(static step => step switch
        {
            IrSpillValue spill => $"spill[{spill.Role}]({Source(step.Node)})",
            IrSpillReference reference => $"ref[{reference.Role}]({Source(step.Node)})",
            IrSpillSplit => $"split({Source(step.Node)})",
            IrSpillCheck => $"check({Source(step.Node)})",
            IrSpillCompoundStore => $"store({Source(step.Node)})",
            IrSpillConditional conditional =>
                "cond{" + string.Join("|", conditional.Branches.Select(static branch => Print(branch))) + "}",
            _ => throw new InvalidOperationException("Unknown step " + step.GetType().Name)
        }));

    private static string Source(IrExpression node) =>
        node.Source.ToLocation(IrTestCases.Compile(Cases)).SourceTree?.GetText().ToString(node.Source.Span) ?? "";
}
