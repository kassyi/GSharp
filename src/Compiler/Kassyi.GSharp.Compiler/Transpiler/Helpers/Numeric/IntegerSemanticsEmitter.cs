using System.Buffers;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.Numeric;

/// <summary>
/// Writes the C++ forms of the integer operators that <see cref="IntegerSemantics"/> chose (#722): a constant as its
/// value, a Prelude call, a masked shift count, and the steps and compound assignments that write their target twice.
/// </summary>
internal static class IntegerSemanticsEmitter
{
    /// <summary>
    /// Writes <paramref name="operation"/> (of <paramref name="node"/>) as its value when
    /// <see cref="IntegerSemantics.GetConstant"/> gives one (<c>3 &lt;&lt; 33</c> is <c>6</c>, a negative value
    /// parenthesized), with the type C# gives it where it is used (<see cref="ConstantAtUse"/>); returns whether it did.
    /// </summary>
    public static bool TryAppendConstant(IOperation? operation, ExpressionSyntax node, ref TranspileContext context)
    {
        if (IntegerSemantics.GetConstant(operation) is not var (type, value))
        {
            return false;
        }

        ConstantAtUseEmitter.Append(node, type, value, ref context);
        return true;
    }

    /// <summary>
    /// The Prelude function of the step of the increment or decrement <paramref name="operation"/> of an integer type
    /// that promotes to <see langword="int"/> or is <see langword="int"/> or <see langword="long"/>
    /// (<paramref name="node"/>): <c>__gsharp_add_i32</c> for <c>++</c>, <c>__gsharp_sub_i32</c> for <c>--</c> (#722,
    /// #1079); null when the C++ operator cannot overflow there (<see cref="AppendStep"/> writes the step).
    /// </summary>
    /// <remarks>
    /// The analysis of a for loop step runs once per step: its result is kept in
    /// <see cref="Emitter.BoundedLoopSteps"/>.
    /// </remarks>
    public static string? GetIncrementHelper(IIncrementOrDecrementOperation operation, ExpressionSyntax node,
        ref TranspileContext context)
    {
        if (IntegerSemantics.GetStepHelper(IntegerStepFacts.Of(operation), undo: false) is not { } helper)
        {
            return null;
        }

        var steps = context.Emitter.BoundedLoopSteps;
        if (!steps.TryGetValue(node, out var bounded))
        {
            bounded = BoundedLoopStep.IsBounded(operation, node, context.Query.SemanticModel);
            steps[node] = bounded;
        }

        return bounded ? null : helper;
    }

    /// <summary>
    /// Writes the count of a shift whose mask is <paramref name="mask"/>: a constant in range as written, any other
    /// constant masked (<c>33</c> is <c>1</c>), and anything else as <c>(&lt;count&gt;&amp;31)</c>.
    /// </summary>
    public static void AppendShiftCount(IOperation? count, ExpressionSyntax syntax, int mask, ref TranspileContext context)
    {
        if (count?.ConstantValue is { HasValue: true, Value: int constant })
        {
            if ((constant & mask) == constant)
            {
                context.Visitor.Visit(syntax);
                return;
            }

            context.Emitter.Writer.Append(constant & mask);
            return;
        }

        using (context.Emitter.Writer.Parentheses())
        {
            AppendOperand(syntax.UnwrapParentheses(), ref context);
            context.Emitter.Writer.Append($"&{mask}");
        }
    }

    /// <summary>
    /// Writes the increment or decrement <paramref name="operation"/> (<paramref name="node"/>, of
    /// <paramref name="operand"/>), for which <see cref="IntegerSemanticsEmitter.GetIncrementHelper"/> gave
    /// <paramref name="step"/>: <c>x=(T)__gsharp_add_i32(x,1)</c> for a statement or a prefix step (parenthesized where
    /// its value is used; the cast narrows to a target narrower than int, #1079), and
    /// <c>(T)__gsharp_sub_i32((x=(T)__gsharp_add_i32(x,1)),1)</c> for a postfix step whose value is used (the old value,
    /// as the step wraps). The target is written twice; the parts of it whose evaluation writes something are evaluated
    /// into temporaries first (<see cref="AppendWithSpilledTarget"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] The target stays an expression: a <c>T&amp;</c> bound to a member of a packed struct
    /// (<c>#pragma pack(1)</c>) is read as aligned (CUDA error 716).
    /// </remarks>
    public static void AppendStep(IIncrementOrDecrementOperation operation, ExpressionSyntax node,
        ExpressionSyntax operand, string step, ref TranspileContext context)
    {
        var cast = IntegerSemantics.GetStepNarrowing(operation);
        var form = !IsValueUsed(node, context.Query.SemanticModel)
            ? StepForm.Statement
            : operation.IsPostfix
                ? StepForm.OldValue
                : StepForm.NewValue;
        var undo = IntegerSemantics.GetStepUndoHelper(operation);
        AppendWithSpilledTarget(operand, value: null, new StepPlan(step, Site: null, cast, form, undo), ref context);
    }

    /// <summary>
    /// Writes the compound assignment <paramref name="operation"/> (<paramref name="node"/>), for which
    /// <see cref="IntegerSemantics.GetCompoundHelper"/> gave <paramref name="binaryHelper"/>, as
    /// <c>x=(T)__gsharp_add_i32(x,y)</c> (parenthesized where its value is used; the cast narrows to a target narrower
    /// than the operator), with the parts of the target whose evaluation writes something in temporaries (see
    /// <see cref="AppendStep"/>). A division passes the place of its divisor check last (<paramref name="site"/>,
    /// <see cref="DivisorCheck"/>).
    /// </summary>
    public static void AppendCompound(ICompoundAssignmentOperation operation, AssignmentExpressionSyntax node,
        string binaryHelper, NullCheckSite? site, ref TranspileContext context)
    {
        var cast = IntegerSemantics.GetCompoundNarrowing(operation);
        var form = IsValueUsed(node, context.Query.SemanticModel) ? StepForm.NewValue : StepForm.Statement;
        var plan = new StepPlan(binaryHelper, site, cast, form, Undo: null);
        AppendWithSpilledTarget(node.Left, node.Right, plan, ref context);
    }

    /// <summary>
    /// Writes <c>&lt;helper&gt;(&lt;left&gt;,&lt;right&gt;)</c>; a division passes the place of its divisor check last
    /// (<paramref name="site"/>, <see cref="DivisorCheck"/>).
    /// </summary>
    public static void AppendCall(string helper, ExpressionSyntax left, ExpressionSyntax right, NullCheckSite? site,
        ref TranspileContext context)
    {
        context.Emitter.Writer.Append(helper);
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(left.UnwrapParentheses());
            context.Emitter.Writer.Append(',');
            context.Visitor.Visit(right.UnwrapParentheses());
            NullCheckSiteWriter.AppendSiteArgument(context.Emitter.Writer, site);
        }
    }

    /// <summary>Writes <c>&lt;helper&gt;(&lt;operand&gt;)</c> (a negation).</summary>
    public static void AppendUnaryCall(string helper, ExpressionSyntax operand, ref TranspileContext context)
    {
        context.Emitter.Writer.Append(helper);
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(operand.UnwrapParentheses());
        }
    }

    // How the value of a step or a compound assignment is used: not at all, the new value, or the old value of a
    // postfix step
    private enum StepForm
    {
        Statement,
        NewValue,
        OldValue
    }

    // What a step or a compound assignment writes: the Prelude function of its operator and the place of its divisor
    // check (a division), the type its result is cast back to, how its value is used, and the function that steps the
    // value back (the old value of a postfix step)
    private readonly record struct StepPlan(string Helper, NullCheckSite? Site, ITypeSymbol? Cast, StepForm Form,
        string? Undo);

    // <target>=(<cast>)<helper>(<target>,<value or 1>) in the form <form>. When finding the target writes something
    // (data[k++].B += 3), those parts are evaluated into temporaries first, in the C# order, and the target is written
    // with them (C# spec §12.21.4: the location is found once):
    // ([&]() { int __gsharp_seq_0 = <k++>; return data[__gsharp_seq_0].B=__gsharp_add_i32(data[__gsharp_seq_0].B,3); }())
    private static void AppendWithSpilledTarget(ExpressionSyntax target, ExpressionSyntax? value, in StepPlan plan,
        ref TranspileContext context)
    {
        var spills = ImmutableArray.CreateBuilder<(ExpressionSyntax Expression, bool Reference)>();
        CollectSpills(target, context.Query.SemanticModel, spills);
        if (spills.Count == 0)
        {
            AppendStepForm(target, value, plan, inSequence: false, ref context);
            return;
        }

        var spilled = context.Emitter.SpilledExpressions;
        try
        {
            using var sequence = EvaluationOrder.BeginSequence(context.Emitter.Writer);
            foreach (var (expression, reference) in spills)
            {
                spilled[expression] = EvaluationOrder.DeclareTemp(ref context, expression, reference);
            }

            sequence.Return();
            AppendStepForm(target, value, plan, inSequence: true, ref context);
        }
        finally
        {
            foreach (var (expression, _) in spills)
            {
                spilled.Remove(expression);
            }
        }
    }

    // The parts of a target whose evaluation writes something, or that interfere with a later part that writes
    // something (#996), in the C# order: an index or a pointer (spilled as its value), or any other part that is not
    // the receiver of an element or member access (spilled as a reference to the location it names, auto&&, as the
    // sequenced compound assignment does)
    private static void CollectSpills(ExpressionSyntax target, SemanticModel model,
        ImmutableArray<(ExpressionSyntax Expression, bool Reference)>.Builder spills)
    {
        var candidates = ImmutableArray.CreateBuilder<(ExpressionSyntax Expression, bool Reference)>();
        CollectCandidates(target, model, candidates);
        var count = candidates.Count;
        if (count == 0)
        {
            return;
        }

        var effects = ArrayPool<ExpressionEffects>.Shared.Rent(count);
        try
        {
            var anyWrites = false;
            for (var i = 0; i < count; i++)
            {
                effects[i] = ExpressionEffects.Of(candidates[i].Expression, model);
                anyWrites |= !effects[i].Writes.IsEmpty ||
                             MemberEffects.IsRefPropertyAccess(candidates[i].Expression, model);
            }

            if (!anyWrites)
            {
                return;
            }

            for (var i = 0; i < count; i++)
            {
                if (!effects[i].Writes.IsEmpty || MemberEffects.IsRefPropertyAccess(candidates[i].Expression, model) ||
                    InterferesWithLaterWrite(effects, i, count))
                {
                    spills.Add(candidates[i]);
                }
            }
        }
        finally
        {
            ArrayPool<ExpressionEffects>.Shared.Return(effects, clearArray: true);
        }
    }

    private static bool InterferesWithLaterWrite(ExpressionEffects[] effects, int index, int count)
    {
        for (var j = index + 1; j < count; j++)
        {
            if (!effects[j].Writes.IsEmpty && effects[index].InterferesWith(effects[j]))
            {
                return true;
            }
        }

        return false;
    }

    private static void CollectCandidates(ExpressionSyntax target, SemanticModel model,
        ImmutableArray<(ExpressionSyntax Expression, bool Reference)>.Builder candidates)
    {
        switch (target)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                CollectCandidates(parenthesized.Expression, model, candidates);
                return;
            case ElementAccessExpressionSyntax element:
                CollectCandidates(element.Expression, model, candidates);
                foreach (var argument in element.ArgumentList.Arguments)
                {
                    candidates.Add((argument.Expression, false));
                }

                return;
            // The getter of a ref-returning property finds the location: once, not once per read and write
            case MemberAccessExpressionSyntax member when MemberEffects.IsRefPropertyAccess(member, model):
                candidates.Add((target, true));
                return;
            case MemberAccessExpressionSyntax member:
                CollectCandidates(member.Expression, model, candidates);
                return;
            case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } indirection:
                candidates.Add((indirection.Operand, false));
                return;
            default:
                candidates.Add((target, true));
                return;
        }
    }

    // The step itself; its value is parenthesized where it is a part of an expression (not the value a sequence returns)
    private static void AppendStepForm(ExpressionSyntax target, ExpressionSyntax? value, in StepPlan plan,
        bool inSequence, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var form = plan.Form;
        if (form == StepForm.Statement || (form == StepForm.NewValue && inSequence))
        {
            AppendRepeatedAssignment(target, value, plan, ref context);
            return;
        }

        if (form == StepForm.NewValue)
        {
            using (writer.Parentheses())
            {
                AppendRepeatedAssignment(target, value, plan, ref context);
            }

            return;
        }

        // The value before the step: the new value stepped back, which wraps back as well
        if (plan.Cast is { } cast)
        {
            using (writer.Parentheses())
            {
                context.Emitter.Dialect.AppendType(ref context, cast);
            }
        }

        writer.Append(plan.Undo ?? plan.Helper);
        using (writer.Parentheses())
        {
            using (writer.Parentheses())
            {
                AppendRepeatedAssignment(target, value, plan, ref context);
            }

            writer.Append(",1");
        }
    }

    // <target>=(<cast>)<helper>(<target>,<value or 1>[,<site>])
    private static void AppendRepeatedAssignment(ExpressionSyntax target, ExpressionSyntax? value, in StepPlan plan,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        context.Visitor.Visit(target);
        writer.Append('=');
        if (plan.Cast is { } cast)
        {
            using (writer.Parentheses())
            {
                context.Emitter.Dialect.AppendType(ref context, cast);
            }
        }

        writer.Append(plan.Helper);
        using (writer.Parentheses())
        {
            context.Visitor.Visit(target.UnwrapParentheses());
            writer.Append(',');
            if (value == null)
            {
                writer.Append('1');
            }
            else
            {
                context.Visitor.Visit(value.UnwrapParentheses());
            }

            NullCheckSiteWriter.AppendSiteArgument(writer, plan.Site);
        }
    }

    /// <summary>
    /// Writes <paramref name="syntax"/> as the left operand of <c>&amp;</c>, parenthesized when its C++ binds more
    /// loosely (an assignment, <c>|</c>, <c>^</c>, <c>&amp;&amp;</c>, <c>||</c>, <c>??</c>); <c>?:</c> is written in
    /// parentheses of its own (ConditionalExpressionTranspilerRule).
    /// </summary>
    private static void AppendOperand(ExpressionSyntax syntax, ref TranspileContext context)
    {
        var loose = syntax is AssignmentExpressionSyntax or
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.BitwiseOrExpression or (int)SyntaxKind.ExclusiveOrExpression or
                (int)SyntaxKind.LogicalAndExpression or (int)SyntaxKind.LogicalOrExpression or
                (int)SyntaxKind.CoalesceExpression };
        if (!loose)
        {
            context.Visitor.Visit(syntax);
            return;
        }

        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(syntax);
        }
    }

    // Whether the value of an increment or assignment is read: not when it is a statement, a part of a for loop or the
    // body of a lambda that returns nothing (the body of Gpu.ForUnroll(0, 4, i => sum += i))
    /// <summary>
    /// Whether the value of the assignment or step <paramref name="node"/> is used: not as a statement, a <c>for</c>
    /// incrementor or the body of a lambda that returns nothing.
    /// </summary>
    internal static bool IsValueUsed(ExpressionSyntax node, SemanticModel model) => node.Parent switch
    {
        ExpressionStatementSyntax or ForStatementSyntax => false,
        AnonymousFunctionExpressionSyntax lambda =>
            model.GetSymbol(lambda) is not IMethodSymbol { ReturnsVoid: true },
        _ => true
    };
}
