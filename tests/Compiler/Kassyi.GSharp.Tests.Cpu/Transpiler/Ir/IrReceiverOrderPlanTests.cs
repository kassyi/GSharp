#nullable enable
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Classifying;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Splitting;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies the split plan of the IR for the receiver of a location and of a call (#991): C# evaluates the receiver
/// before the operands that come after it, so the plan evaluates it before the split, also when one of those operands
/// writes it.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrReceiverOrderPlanTests
{
    private const string Cases = "Ir/IrReceiverOrderCases.cs";

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("IndexCallReplacesArray",
        "spill[SplitArgument](d) split(ReplaceArrayAndReturnZero(ref d, other)) " +
        "spill[SplitArgument](ReplaceArrayAndReturnZero(ref d, other) + ThreadIndex.X) " +
        "check(d[ReplaceArrayAndReturnZero(ref d, other) + ThreadIndex.X]) " +
        "split(AddAfterBarrier(ref d[ReplaceArrayAndReturnZero(ref d, other) + ThreadIndex.X], 1))")]
    [InlineData("IndexWritesReceiver",
        "spill[SplitArgument](d) spill[SplitArgument]((d = other).Length - other.Length + t) " +
        "check(d[(d = other).Length - other.Length + t]) " +
        "split(SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5))")]
    [InlineData("IndexWritesReceiverOfAssignment",
        "spill[TargetPart](d) spill[TargetPart]((d = other).Length - other.Length + t) split(Suspend())")]
    [InlineData("IndexWritesReceiverOfCompound",
        "spill[TargetPart](d) spill[TargetPart]((d = other).Length - other.Length + t) " +
        "spill[CompoundRead](d[(d = other).Length - other.Length + t]) split(Suspend()) " +
        "store(d[(d = other).Length - other.Length + t] += Suspend())")]
    public void Plan_IndexThatWritesTheArrayOfTheElement_EvaluatesTheArrayFirst(string kernel, string expected)
    {
        Assert.Equal(expected, PrintLast(kernel));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("PureIndex", "check(d[t]) split(SetAfterBarrier(ref d[t], 5))")]
    [InlineData("IndexWritesAnotherVariable",
        "spill[SplitArgument](u = t) check(d[u = t]) split(SetAfterBarrier(ref d[u = t], 5))")]
    public void Plan_IndexThatLeavesTheArrayAlone_KeepsTheArrayInPlace(string kernel, string expected)
    {
        Assert.Equal(expected, PrintLast(kernel));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("InReceiverOfASplitArgument",
        "spill[EarlierOperand](p) cond{spill[SplitArgument](SetXAndReturn(ref alias, 500)) " +
        "split(SuspendValue(SetXAndReturn(ref alias, 500)))|}")]
    [InlineData("InReceiverOfASplitCall",
        "spill[EarlierOperand](p) spill[SplitArgument](SetXAndReturn(ref alias, 500)) " +
        "split(SuspendValue(SetXAndReturn(ref alias, 500)))")]
    [InlineData("InReceiverOfASuspendingMethod",
        "spill[SplitReceiver](p) spill[SplitArgument](SetXAndReturn(ref alias, 500)) " +
        "split(SuspendValue(SetXAndReturn(ref alias, 500))) " +
        "split(p.SuspendingAdd(SuspendValue(SetXAndReturn(ref alias, 500))))")]
    [InlineData("InReceiverOfASuspendingMethodWithAPlainArgument",
        "spill[SplitReceiver](p) spill[SplitArgument](SetXAndReturn(ref alias, 500)) " +
        "split(p.SuspendingAdd(SetXAndReturn(ref alias, 500)))")]
    public void Plan_CopiedReceiverOfAMutatingMethod_IsEvaluatedAsTheCopyBeforeTheArguments(string kernel,
        string expected)
    {
        Assert.Equal(expected, PrintLast(kernel));
    }

    // A variable passed by ref is taken as written where the argument is evaluated, so the receiver that may be the same
    // variable is copied first (the planner and the comparison of the tests read the effects of an argument the same way)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_RefArgumentOfASplitCall_IsTakenAsAWriteOfTheReceiver()
    {
        Assert.Equal("spill[SplitReceiver](p) split(p.SuspendingCombine(ref alias))",
            PrintLast("InReceiverOfASuspendingMethodWithARefArgument"));
    }

    // The copy is the receiver the call has (a field of the in parameter, one of two calls on it), not another node of
    // the same text
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ReadonlyFieldReceiver",
        "spill[EarlierOperand](h.Inner) spill[SplitArgument](SetXAndReturn(ref alias, 500)) " +
        "split(SuspendValue(SetXAndReturn(ref alias, 500)))")]
    [InlineData("TwoCallsOnTheSameInReceiver",
        "spill[EarlierOperand](p) split(Suspend()) spill[LeftOperand](p.AddGet(Suspend())) " +
        "spill[SplitArgument](SetXAndReturn(ref alias, 500)) split(SuspendValue(SetXAndReturn(ref alias, 500)))")]
    [InlineData("TwoCopiedCallsOnTheSameInReceiver",
        "spill[EarlierOperand](p) split(Suspend()) spill[EarlierOperand](p.AddGet(Suspend())) " +
        "spill[EarlierOperand](p) spill[SplitArgument](SetXAndReturn(ref alias, 500)) " +
        "split(SuspendValue(SetXAndReturn(ref alias, 500)))")]
    public void Plan_CopiedReceiverThatIsNotAVariable_IsSpilledOnceAsTheCopy(string kernel, string expected)
    {
        Assert.Equal(expected, PrintLast(kernel));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("RefReceiverOfASplitArgument")]
    [InlineData("ReadonlyMethodOnInReceiver")]
    public void Plan_ReceiverThatIsNotCopied_IsNotSpilledAsACopy(string kernel)
    {
        Assert.DoesNotContain("(p)", PrintLast(kernel));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("InReceiverOfAnIndexer", "ReadOnlyVariableReceiver")]
    public void Plan_CopiedReceiverOfAnAccessor_LeavesTheStatementToTheSyntaxPasses(string kernel, string expected)
    {
        var last = Plan(kernel).Statements[^1];

        Assert.Equal(Enum.Parse<IrSpillFallback>(expected), last.Fallback);
        Assert.Empty(last.Steps);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_ReadonlyFieldWrittenByItsConstructor_CallsTheMethodOnTheField()
    {
        var plan = PrintLast(".ctor", "IrReceiverOrderCases.ConstructorHolder");

        Assert.DoesNotContain("(Inner)", plan);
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

    private static IrSpillPlan Plan(string kernel, string type = "IrReceiverOrderCases.Cases")
    {
        var compilation = IrTestCases.Compile(Cases);
        var method = IrTestCases.Build(Cases, type, kernel);
        return IrSpillPlanner.Plan(IrClassifier.Classify(method, compilation), compilation);
    }

    private static string PrintLast(string kernel, string type = "IrReceiverOrderCases.Cases")
    {
        var last = Plan(kernel, type).Statements[^1];
        Assert.Equal(IrSpillFallback.None, last.Fallback);
        return Print(last.Steps);
    }

    // spill[<role>](<source>), split(<source>), check(<source>), store(<source>), cond{<branch>|<branch>}
    private static string Print(IEnumerable<IrSpillStep> steps) =>
        string.Join(" ", steps.Select(static step => step switch
        {
            IrSpillValue spill => $"spill[{spill.Role}]({Source(step.Node)})",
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
