#nullable enable
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Classifying;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Splitting;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies that one rule plans every span variable that is the receiver of <c>Slice</c> or the target of an indexer
/// whose argument holds a split (#991), by the root of its access path: a local or a by-value parameter, and a field of
/// one, stays where it stands; a ref local or a ref parameter, and a field of one, is selected once into a reference
/// before the arguments, whatever the argument does (assigns the span through the root or through another name of its
/// variable, or rebinds the ref). The rows are the cells of one table: root by path by member by argument.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrReceiverMatrixPlanTests
{
    private const string Cases = "Ir/IrReceiverMatrixCases.cs";

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LocalVarSliceThrough",
        "spill[LeftOperand]((v = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("LocalVarIndexThrough",
        "spill[LeftOperand]((v = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("LocalVarIndexValueThrough",
        "spill[TargetPart]((v = log.AsSpan(t, 1)).Length - 1) check(v[(v = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("LocalFieldSliceThrough",
        "spill[LeftOperand]((v.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("LocalFieldIndexThrough",
        "spill[LeftOperand]((v.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("LocalFieldIndexValueThrough",
        "spill[TargetPart]((v.S = log.AsSpan(t, 1)).Length - 1) check(v.S[(v.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("LocalNestedSliceThrough",
        "spill[LeftOperand]((v.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("LocalNestedIndexThrough",
        "spill[LeftOperand]((v.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("LocalNestedIndexValueThrough",
        "spill[TargetPart]((v.H.S = log.AsSpan(t, 1)).Length - 1) check(v.H.S[(v.H.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefLocalVarSliceThrough",
        "ref[EarlierOperand](r) spill[LeftOperand]((r = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalVarSliceReferent",
        "ref[EarlierOperand](r) spill[LeftOperand]((v = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalVarSliceRebind",
        "ref[EarlierOperand](r) spill[LeftOperand]((r = ref v2).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalVarIndexThrough",
        "ref[TargetPart](r) spill[LeftOperand]((r = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalVarIndexReferent",
        "ref[TargetPart](r) spill[LeftOperand]((v = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalVarIndexRebind",
        "ref[TargetPart](r) spill[LeftOperand]((r = ref v2).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalVarIndexValueThrough",
        "ref[TargetPart](r) spill[TargetPart]((r = log.AsSpan(t, 1)).Length - 1) check(r[(r = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefLocalVarIndexValueReferent",
        "ref[TargetPart](r) spill[TargetPart]((v = log.AsSpan(t, 1)).Length - 1) check(r[(v = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefLocalVarIndexValueRebind",
        "ref[TargetPart](r) spill[TargetPart]((r = ref v2).Length - 1) check(r[(r = ref v2).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefLocalFieldSliceThrough",
        "ref[EarlierOperand](r.S) spill[LeftOperand]((r.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalFieldSliceReferent",
        "ref[EarlierOperand](r.S) spill[LeftOperand]((v.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalFieldSliceRebind",
        "ref[EarlierOperand](r.S) spill[LeftOperand]((r = ref v2).S.Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalFieldIndexThrough",
        "ref[TargetPart](r.S) spill[LeftOperand]((r.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalFieldIndexReferent",
        "ref[TargetPart](r.S) spill[LeftOperand]((v.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalFieldIndexRebind",
        "ref[TargetPart](r.S) spill[LeftOperand]((r = ref v2).S.Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalFieldIndexValueThrough",
        "ref[TargetPart](r.S) spill[TargetPart]((r.S = log.AsSpan(t, 1)).Length - 1) check(r.S[(r.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefLocalFieldIndexValueReferent",
        "ref[TargetPart](r.S) spill[TargetPart]((v.S = log.AsSpan(t, 1)).Length - 1) check(r.S[(v.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefLocalFieldIndexValueRebind",
        "ref[TargetPart](r.S) spill[TargetPart]((r = ref v2).S.Length - 1) check(r.S[(r = ref v2).S.Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefLocalNestedSliceThrough",
        "ref[EarlierOperand](r.H.S) spill[LeftOperand]((r.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalNestedSliceReferent",
        "ref[EarlierOperand](r.H.S) spill[LeftOperand]((v.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalNestedSliceRebind",
        "ref[EarlierOperand](r.H.S) spill[LeftOperand]((r = ref v2).H.S.Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalNestedIndexThrough",
        "ref[TargetPart](r.H.S) spill[LeftOperand]((r.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalNestedIndexReferent",
        "ref[TargetPart](r.H.S) spill[LeftOperand]((v.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalNestedIndexRebind",
        "ref[TargetPart](r.H.S) spill[LeftOperand]((r = ref v2).H.S.Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefLocalNestedIndexValueThrough",
        "ref[TargetPart](r.H.S) spill[TargetPart]((r.H.S = log.AsSpan(t, 1)).Length - 1) check(r.H.S[(r.H.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefLocalNestedIndexValueReferent",
        "ref[TargetPart](r.H.S) spill[TargetPart]((v.H.S = log.AsSpan(t, 1)).Length - 1) check(r.H.S[(v.H.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefLocalNestedIndexValueRebind",
        "ref[TargetPart](r.H.S) spill[TargetPart]((r = ref v2).H.S.Length - 1) check(r.H.S[(r = ref v2).H.S.Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefParamVarSliceThrough",
        "ref[EarlierOperand](p) spill[LeftOperand]((p = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamVarSliceReferent",
        "ref[EarlierOperand](p) spill[LeftOperand]((q = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamVarSliceRebind",
        "ref[EarlierOperand](p) spill[LeftOperand]((p = ref other).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamVarIndexThrough",
        "ref[TargetPart](p) spill[LeftOperand]((p = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamVarIndexReferent",
        "ref[TargetPart](p) spill[LeftOperand]((q = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamVarIndexRebind",
        "ref[TargetPart](p) spill[LeftOperand]((p = ref other).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamVarIndexValueThrough",
        "ref[TargetPart](p) spill[TargetPart]((p = log.AsSpan(t, 1)).Length - 1) check(p[(p = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefParamVarIndexValueReferent",
        "ref[TargetPart](p) spill[TargetPart]((q = log.AsSpan(t, 1)).Length - 1) check(p[(q = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefParamVarIndexValueRebind",
        "ref[TargetPart](p) spill[TargetPart]((p = ref other).Length - 1) check(p[(p = ref other).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefParamFieldSliceThrough",
        "ref[EarlierOperand](p.S) spill[LeftOperand]((p.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamFieldSliceReferent",
        "ref[EarlierOperand](p.S) spill[LeftOperand]((q.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamFieldSliceRebind",
        "ref[EarlierOperand](p.S) spill[LeftOperand]((p = ref other).S.Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamFieldIndexThrough",
        "ref[TargetPart](p.S) spill[LeftOperand]((p.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamFieldIndexReferent",
        "ref[TargetPart](p.S) spill[LeftOperand]((q.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamFieldIndexRebind",
        "ref[TargetPart](p.S) spill[LeftOperand]((p = ref other).S.Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamFieldIndexValueThrough",
        "ref[TargetPart](p.S) spill[TargetPart]((p.S = log.AsSpan(t, 1)).Length - 1) check(p.S[(p.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefParamFieldIndexValueReferent",
        "ref[TargetPart](p.S) spill[TargetPart]((q.S = log.AsSpan(t, 1)).Length - 1) check(p.S[(q.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefParamFieldIndexValueRebind",
        "ref[TargetPart](p.S) spill[TargetPart]((p = ref other).S.Length - 1) check(p.S[(p = ref other).S.Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefParamNestedSliceThrough",
        "ref[EarlierOperand](p.H.S) spill[LeftOperand]((p.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamNestedSliceReferent",
        "ref[EarlierOperand](p.H.S) spill[LeftOperand]((q.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamNestedSliceRebind",
        "ref[EarlierOperand](p.H.S) spill[LeftOperand]((p = ref other).H.S.Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamNestedIndexThrough",
        "ref[TargetPart](p.H.S) spill[LeftOperand]((p.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamNestedIndexReferent",
        "ref[TargetPart](p.H.S) spill[LeftOperand]((q.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamNestedIndexRebind",
        "ref[TargetPart](p.H.S) spill[LeftOperand]((p = ref other).H.S.Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("RefParamNestedIndexValueThrough",
        "ref[TargetPart](p.H.S) spill[TargetPart]((p.H.S = log.AsSpan(t, 1)).Length - 1) check(p.H.S[(p.H.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefParamNestedIndexValueReferent",
        "ref[TargetPart](p.H.S) spill[TargetPart]((q.H.S = log.AsSpan(t, 1)).Length - 1) check(p.H.S[(q.H.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("RefParamNestedIndexValueRebind",
        "ref[TargetPart](p.H.S) spill[TargetPart]((p = ref other).H.S.Length - 1) check(p.H.S[(p = ref other).H.S.Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("InParamVarSliceReferent",
        "ref[EarlierOperand](p) spill[LeftOperand]((q = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("InParamVarIndexReferent",
        "ref[TargetPart](p) spill[LeftOperand]((q = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("InParamVarIndexValueReferent",
        "ref[TargetPart](p) spill[TargetPart]((q = log.AsSpan(t, 1)).Length - 1) check(p[(q = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("InParamFieldSliceReferent",
        "ref[EarlierOperand](p.S) spill[LeftOperand]((q.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("InParamFieldIndexReferent",
        "ref[TargetPart](p.S) spill[LeftOperand]((q.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("InParamFieldIndexValueReferent",
        "ref[TargetPart](p.S) spill[TargetPart]((q.S = log.AsSpan(t, 1)).Length - 1) check(p.S[(q.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("InParamNestedSliceReferent",
        "ref[EarlierOperand](p.H.S) spill[LeftOperand]((q.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("InParamNestedIndexReferent",
        "ref[TargetPart](p.H.S) spill[LeftOperand]((q.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("InParamNestedIndexValueReferent",
        "ref[TargetPart](p.H.S) spill[TargetPart]((q.H.S = log.AsSpan(t, 1)).Length - 1) check(p.H.S[(q.H.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("ValueParamVarSliceThrough",
        "spill[LeftOperand]((p = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("ValueParamVarIndexThrough",
        "spill[LeftOperand]((p = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("ValueParamVarIndexValueThrough",
        "spill[TargetPart]((p = log.AsSpan(t, 1)).Length - 1) check(p[(p = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("ValueParamFieldSliceThrough",
        "spill[LeftOperand]((p.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("ValueParamFieldIndexThrough",
        "spill[LeftOperand]((p.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("ValueParamFieldIndexValueThrough",
        "spill[TargetPart]((p.S = log.AsSpan(t, 1)).Length - 1) check(p.S[(p.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    [InlineData("ValueParamNestedSliceThrough",
        "spill[LeftOperand]((p.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("ValueParamNestedIndexThrough",
        "spill[LeftOperand]((p.H.S = log.AsSpan(t, 1)).Length) split(Warp.ShuffleSync(0xFFFFFFFFu, 1, 0))")]
    [InlineData("ValueParamNestedIndexValueThrough",
        "spill[TargetPart]((p.H.S = log.AsSpan(t, 1)).Length - 1) check(p.H.S[(p.H.S = log.AsSpan(t, 1)).Length - 1]) split(Warp.ShuffleSync(0xFFFFFFFFu, 5, 0))")]
    public void Plan_SpanReceiverByRootAndPath_FollowsTheOneRule(string name, string expected)
    {
        var actual = PrintLast(name);
        Assert.True(expected == actual, "Actual plan: ACTUAL<<" + actual + ">>");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Verify_EveryStackPlanOfTheMatrix_KeepsTheInvariants()
    {
        var compilation = IrTestCases.Compile(Cases);
        var violations = new List<string>();
        var applied = 0;
        foreach (var name in Names)
        {
            var method = IrTestCases.Build(Cases, "IrReceiverMatrixCases.Cases", name);
            var plan = IrSpillPlanner.Plan(IrClassifier.Classify(method, compilation), compilation, IrSpillForm.Stack);
            foreach (var statement in plan.Statements.Where(static s => s.Fallback == IrSpillFallback.None))
            {
                if (IrSpillRewriter.Apply(statement).TryGetLowered(out var lowered))
                {
                    applied++;
                    violations.AddRange(IrLoweredInvariants.Verify(statement, lowered, compilation)
                        .Select(v => name + ": " + v));
                }
            }
        }

        Assert.Equal(81, applied);
        Assert.Empty(violations);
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

    private static string PrintLast(string name)
    {
        var compilation = IrTestCases.Compile(Cases);
        var method = IrTestCases.Build(Cases, "IrReceiverMatrixCases.Cases", name);
        var last = IrSpillPlanner.Plan(IrClassifier.Classify(method, compilation), compilation, IrSpillForm.Stack).Statements[^1];
        Assert.Equal(IrSpillFallback.None, last.Fallback);
        return Print(last.Steps, compilation);
    }

    // spill[<role>](<source>), ref[<role>](<source>), split(<source>), check(<source>), store(<source>),
    // cond{<branch>|<branch>}
    private static string Print(IEnumerable<IrSpillStep> steps, Microsoft.CodeAnalysis.Compilation compilation) =>
        string.Join(" ", steps.Select(step => step switch
        {
            IrSpillValue spill => $"spill[{spill.Role}]({Source(step.Node, compilation)})",
            IrSpillReference reference => $"ref[{reference.Role}]({Source(step.Node, compilation)})",
            IrSpillSplit => $"split({Source(step.Node, compilation)})",
            IrSpillCheck => $"check({Source(step.Node, compilation)})",
            IrSpillCompoundStore => $"store({Source(step.Node, compilation)})",
            IrSpillConditional conditional =>
                "cond{" + string.Join("|", conditional.Branches.Select(branch => Print(branch, compilation))) + "}",
            _ => throw new InvalidOperationException("Unknown step " + step.GetType().Name)
        }));

    private static string Source(IrExpression node, Microsoft.CodeAnalysis.Compilation compilation) =>
        node.Source.ToLocation(compilation).SourceTree?.GetText().ToString(node.Source.Span) ?? "";

    private static readonly string[] Names =
    [
        "LocalVarSliceThrough",
        "LocalVarIndexThrough",
        "LocalVarIndexValueThrough",
        "LocalFieldSliceThrough",
        "LocalFieldIndexThrough",
        "LocalFieldIndexValueThrough",
        "LocalNestedSliceThrough",
        "LocalNestedIndexThrough",
        "LocalNestedIndexValueThrough",
        "RefLocalVarSliceThrough",
        "RefLocalVarSliceReferent",
        "RefLocalVarSliceRebind",
        "RefLocalVarIndexThrough",
        "RefLocalVarIndexReferent",
        "RefLocalVarIndexRebind",
        "RefLocalVarIndexValueThrough",
        "RefLocalVarIndexValueReferent",
        "RefLocalVarIndexValueRebind",
        "RefLocalFieldSliceThrough",
        "RefLocalFieldSliceReferent",
        "RefLocalFieldSliceRebind",
        "RefLocalFieldIndexThrough",
        "RefLocalFieldIndexReferent",
        "RefLocalFieldIndexRebind",
        "RefLocalFieldIndexValueThrough",
        "RefLocalFieldIndexValueReferent",
        "RefLocalFieldIndexValueRebind",
        "RefLocalNestedSliceThrough",
        "RefLocalNestedSliceReferent",
        "RefLocalNestedSliceRebind",
        "RefLocalNestedIndexThrough",
        "RefLocalNestedIndexReferent",
        "RefLocalNestedIndexRebind",
        "RefLocalNestedIndexValueThrough",
        "RefLocalNestedIndexValueReferent",
        "RefLocalNestedIndexValueRebind",
        "RefParamVarSliceThrough",
        "RefParamVarSliceReferent",
        "RefParamVarSliceRebind",
        "RefParamVarIndexThrough",
        "RefParamVarIndexReferent",
        "RefParamVarIndexRebind",
        "RefParamVarIndexValueThrough",
        "RefParamVarIndexValueReferent",
        "RefParamVarIndexValueRebind",
        "RefParamFieldSliceThrough",
        "RefParamFieldSliceReferent",
        "RefParamFieldSliceRebind",
        "RefParamFieldIndexThrough",
        "RefParamFieldIndexReferent",
        "RefParamFieldIndexRebind",
        "RefParamFieldIndexValueThrough",
        "RefParamFieldIndexValueReferent",
        "RefParamFieldIndexValueRebind",
        "RefParamNestedSliceThrough",
        "RefParamNestedSliceReferent",
        "RefParamNestedSliceRebind",
        "RefParamNestedIndexThrough",
        "RefParamNestedIndexReferent",
        "RefParamNestedIndexRebind",
        "RefParamNestedIndexValueThrough",
        "RefParamNestedIndexValueReferent",
        "RefParamNestedIndexValueRebind",
        "InParamVarSliceReferent",
        "InParamVarIndexReferent",
        "InParamVarIndexValueReferent",
        "InParamFieldSliceReferent",
        "InParamFieldIndexReferent",
        "InParamFieldIndexValueReferent",
        "InParamNestedSliceReferent",
        "InParamNestedIndexReferent",
        "InParamNestedIndexValueReferent",
        "ValueParamVarSliceThrough",
        "ValueParamVarIndexThrough",
        "ValueParamVarIndexValueThrough",
        "ValueParamFieldSliceThrough",
        "ValueParamFieldIndexThrough",
        "ValueParamFieldIndexValueThrough",
        "ValueParamNestedSliceThrough",
        "ValueParamNestedIndexThrough",
        "ValueParamNestedIndexValueThrough"
    ];
}
