using Kassyi.GSharp.Compiler.Backends.Cpp;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>
/// Writes the lifted operators of <c>Nullable&lt;T&gt;</c> operands (<c>p + q</c>, <c>p &lt; 4</c>, <c>x &amp; y</c> of
/// <c>bool?</c>) as the test of <c>HasValue</c> and the operator on the values that C# lowers them to
/// (<see cref="LiftedOperators"/>; Roslyn <c>LocalRewriter_BinaryOperator</c>). C++ has no operator for
/// <c>System_Nullable</c>.
/// </summary>
/// <remarks>
/// Every operand is evaluated into a temporary of the type the operator takes it as, left first, in a lambda
/// (<see cref="EvaluationOrder"/>), so that the operands are evaluated once, in the C# order, and converted as C#
/// converts them. The operation on the values runs only when every operand has one, so a division checks its divisor
/// only then, as C# does.
/// </remarks>
internal static class LiftedOperatorEmitter
{
    /// <summary>
    /// Writes <paramref name="node"/> (the binary expression of <paramref name="operation"/>) when
    /// <paramref name="operation"/> is a lifted predefined operator; returns whether it did.
    /// </summary>
    public static bool TryAppendBinary(BinaryExpressionSyntax node, IBinaryOperation? operation,
        ref TranspileContext context)
    {
        if (operation == null || LiftedOperators.PlanBinary(operation) is not { } plan)
        {
            return false;
        }

        AppendBinary(node, operation.Syntax, in plan, ref context);
        return true;
    }

    // ([&]() { <T0> __gsharp_seq_0 = <left>; <T1> __gsharp_seq_1 = <right>; return <result>; }())
    private static void AppendBinary(BinaryExpressionSyntax node, SyntaxNode original, in LiftedBinaryPlan plan,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var valuesType = plan.Left.Kind == LiftedOperandKind.NullConstant ? plan.Right.Type : plan.Left.Type;
        var facts = new IntegerBinaryFacts(
            plan.Kind,
            plan.Form == LiftedBinaryForm.Comparison ? valuesType.UnwrapNullable() : plan.ResultValueType,
            plan.Left.Type.UnwrapNullable(),
            IsBuiltIn: true,
            HasConstantValue: false,
            Left: null,
            Right: null);
        var helper = plan.Form == LiftedBinaryForm.Arithmetic ? IntegerSemantics.GetBinaryHelper(in facts) : null;
        var site = DivisorCheckEmitter.PlanSite(helper, node, ref context);

        using var sequence = EvaluationOrder.BeginSequence(writer);
        var isLogic = plan.Form == LiftedBinaryForm.BooleanLogic;
        var left = DeclareOperand(plan.Left, isLogic ? plan.ResultType : null, original, node, ref context);
        var right = DeclareOperand(plan.Right, isLogic ? plan.ResultType : null, original, node, ref context);
        sequence.Return();
        switch (plan.Form)
        {
            case LiftedBinaryForm.Comparison:
                AppendComparison(plan.Kind, left, right, ref context);
                break;
            case LiftedBinaryForm.BooleanLogic:
                AppendBooleanLogic(plan.Kind, left.Number, right.Number, ref context);
                break;
            default:
                AppendArithmetic(node, in plan, left, right, in facts, helper, site, ref context);
                break;
        }
    }

    // The temporary of an operand: a null constant has none, and an operand of a bool? operator is a bool? whatever it
    // was (logicType)
    // (original is the expression the semantic model knows, lowered the one that is written: see LoweredOperands)
    private static LiftedTemp DeclareOperand(in LiftedOperand operand, ITypeSymbol? logicType, SyntaxNode original,
        SyntaxNode lowered, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var kind = logicType != null ? LiftedOperandKind.Nullable : operand.Kind;
        if (operand.Kind == LiftedOperandKind.NullConstant && logicType == null)
        {
            return new LiftedTemp(LiftedOperandKind.NullConstant, -1);
        }

        var type = logicType ?? operand.Type;
        var number = EvaluationOrder.BeginTypedDeclaration(ref context, type);
        if (LoweredOperands.Counterpart(operand.Syntax, original, lowered) is { } syntax)
        {
            context.Visitor.Visit(syntax);
        }
        else
        {
            context.Emitter.Dialect.AppendType(ref context, type);
            writer.Append("()");
        }

        writer.AppendLine(";");
        return new LiftedTemp(kind, number);
    }

    // <has every value> ? R(<operation on the values>) : R(); a null constant makes the result null, and operands that
    // are never null give R(<operation on the values>)
    private static void AppendArithmetic(BinaryExpressionSyntax node, in LiftedBinaryPlan plan, LiftedTemp left,
        LiftedTemp right, in IntegerBinaryFacts facts, string? helper, NullCheckSite? site, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (left.Kind == LiftedOperandKind.NullConstant || right.Kind == LiftedOperandKind.NullConstant)
        {
            AppendResultType(plan.ResultType, ref context);
            writer.Append("()");
            return;
        }

        // Two operands that are never null ((int?)x + 1) leave nothing to test: the result always has a value
        var leftMayBeNull = left.Kind == LiftedOperandKind.Nullable;
        var rightMayBeNull = right.Kind == LiftedOperandKind.Nullable;
        if (leftMayBeNull)
        {
            AppendHasValue(left, ref context);
        }

        if (leftMayBeNull && rightMayBeNull)
        {
            writer.Append(" & ");
        }

        if (rightMayBeNull)
        {
            AppendHasValue(right, ref context);
        }

        writer.AppendIf(leftMayBeNull || rightMayBeNull, " ? ");
        AppendResultType(plan.ResultType, ref context);
        using (writer.Parentheses())
        {
            AppendOperation(node, plan.Kind, plan.ResultValueType, left, right, in facts, helper, site, ref context);
        }

        if (!leftMayBeNull && !rightMayBeNull)
        {
            return;
        }

        writer.Append(" : ");
        AppendResultType(plan.ResultType, ref context);
        writer.Append("()");
    }

    // The operation on the values: a Prelude call, a masked shift, fmod or the C++ operator, cast back for an enum
    private static void AppendOperation(SyntaxNode node, BinaryOperatorKind kind, ITypeSymbol resultValueType,
        LiftedTemp left, LiftedTemp right, in IntegerBinaryFacts facts, string? helper, NullCheckSite? site,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (helper != null)
        {
            writer.Append(helper);
            using (writer.Parentheses())
            {
                AppendValue(left, ref context);
                writer.Append(',');
                AppendValue(right, ref context);
                NullCheckSiteWriter.AppendSiteArgument(writer, site);
            }

            return;
        }

        if (FloatingPointRemainder.GetHelper(kind, isBuiltIn: true, resultValueType) is { } remainder)
        {
            writer.Append(remainder);
            using (writer.Parentheses())
            {
                AppendValue(left, ref context);
                writer.Append(',');
                AppendValue(right, ref context);
            }

            return;
        }

        var mask = IntegerSemantics.GetShiftMask(in facts);
        if (kind == BinaryOperatorKind.UnsignedRightShift && mask == 0)
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node, node.Kind().ToString());
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return;
        }

        var narrow = IntegerSemantics.TryGetNarrowEnumResultType(in facts, out var narrowType);
        if (narrow)
        {
            ArithmeticConversionsEmitter.AppendConversion(narrowType!, ref context);
        }

        using (narrow ? writer.Parentheses() : default)
        {
            AppendValue(left, ref context);
            writer.Append(OperatorText(kind));
            if (mask != 0)
            {
                using (writer.Parentheses())
                {
                    AppendValue(right, ref context);
                    writer.Append($"&{mask}");
                }
            }
            else
            {
                AppendValue(right, ref context);
            }
        }
    }

    // ((lv == rv) && (lh == rh)) for ==, its negation for !=, (lv < rv && lh && rh) for the others: false whenever an
    // operand is null, except that two nulls are equal. The values of a null are the default, so an equal pair of values
    // with different HasValue is told apart by the HasValue test. This relies on the invariant of System_Nullable that
    // !HasValue implies Value is the default of T, whatever built the value (a constructor, a lifted operator, a
    // conversion from another Nullable): a null that held another value would compare equal to it
    internal static void AppendComparison(BinaryOperatorKind kind, LiftedTemp left, LiftedTemp right,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        var isEquality = kind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals;
        var isNegated = kind == BinaryOperatorKind.NotEquals;
        if (left.Kind == LiftedOperandKind.NullConstant || right.Kind == LiftedOperandKind.NullConstant)
        {
            var other = left.Kind == LiftedOperandKind.NullConstant ? right : left;
            if (!isEquality || other.Kind == LiftedOperandKind.NonNull)
            {
                writer.Append(isNegated ? "true" : "false");
                return;
            }

            if (isNegated)
            {
                AppendHasValue(other, ref context);
            }
            else
            {
                writer.Append('!');
                AppendHasValue(other, ref context);
            }

            return;
        }

        if (isNegated)
        {
            writer.Append('!');
        }

        using (writer.Parentheses())
        {
            AppendValue(left, ref context);
            writer.Append(isEquality ? "==" : OperatorText(kind));
            AppendValue(right, ref context);
            if (isEquality && left.Kind == LiftedOperandKind.Nullable && right.Kind == LiftedOperandKind.Nullable)
            {
                writer.Append(" && ");
                AppendHasValue(left, ref context);
                writer.Append("==");
                AppendHasValue(right, ref context);
                return;
            }

            AppendHasValueTests(left, ref context);
            AppendHasValueTests(right, ref context);
        }
    }

    // && <temporary>.HasValue for an operand that may be null
    private static void AppendHasValueTests(LiftedTemp operand, ref TranspileContext context)
    {
        if (operand.Kind != LiftedOperandKind.Nullable)
        {
            return;
        }

        context.Emitter.Writer.Append(" && ");
        AppendHasValue(operand, ref context);
    }

    // x & y is (x.Value || !(y.Value || x.HasValue)) ? y : x, x | y the same test with the arms swapped (Roslyn
    // LowerLiftedBooleanOperator): a null has the Value false
    private static void AppendBooleanLogic(BinaryOperatorKind kind, int left, int right, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using (writer.Parentheses())
        {
            EvaluationOrder.AppendTempName(writer, left);
            writer.Append(".Value || !");
            using (writer.Parentheses())
            {
                EvaluationOrder.AppendTempName(writer, right);
                writer.Append(".Value || ");
                EvaluationOrder.AppendTempName(writer, left);
                writer.Append(".HasValue");
            }
        }

        writer.Append(" ? ");
        EvaluationOrder.AppendTempName(writer, kind == BinaryOperatorKind.And ? right : left);
        writer.Append(" : ");
        EvaluationOrder.AppendTempName(writer, kind == BinaryOperatorKind.And ? left : right);
    }

    /// <summary>
    /// Writes the lifted predefined unary operator <paramref name="operation"/> (<c>-p</c>, <c>+p</c>, <c>~p</c>,
    /// <c>!b</c> of a <c>Nullable</c> operand) of <paramref name="node"/>; returns whether it did.
    /// </summary>
    /// <remarks>
    /// <c>([&amp;]() { T? t = &lt;operand&gt;; return t.HasValue ? R(&lt;operation on t.Value&gt;) : R(); }())</c>
    /// (Roslyn <c>LocalRewriter_UnaryOperator</c>).
    /// </remarks>
    public static bool TryAppendUnary(ExpressionSyntax node, IOperation? operation, ref TranspileContext context)
    {
        if (operation is not IUnaryOperation { IsLifted: true, OperatorMethod: null, Type: { } resultType } unary ||
            LiftedOperators.ClassifyOperand(unary.Operand) is not { Kind: LiftedOperandKind.Nullable } operand)
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        var valueType = resultType.UnwrapNullable();
        var facts = new IntegerUnaryFacts(unary.OperatorKind, valueType, IsBuiltIn: true, HasConstantValue: false,
            Operand: null);
        using var sequence = EvaluationOrder.BeginSequence(writer);
        var temp = DeclareOperand(operand, logicType: null, unary.Syntax, node, ref context);
        sequence.Return();
        AppendHasValue(temp, ref context);
        writer.Append(" ? ");
        AppendResultType(resultType, ref context);
        using (writer.Parentheses())
        {
            AppendUnaryOperation(unary.OperatorKind, in facts, temp, ref context);
        }

        writer.Append(" : ");
        AppendResultType(resultType, ref context);
        writer.Append("()");
        return true;
    }

    // -t.Value (a Prelude call where it can wrap), +t.Value, ~t.Value (cast back for a narrow enum), !t.Value
    private static void AppendUnaryOperation(UnaryOperatorKind kind, in IntegerUnaryFacts facts, LiftedTemp operand,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (kind == UnaryOperatorKind.Minus && IntegerSemantics.GetNegationHelper(in facts) is { } helper)
        {
            writer.Append(helper);
            using (writer.Parentheses())
            {
                AppendValue(operand, ref context);
            }

            return;
        }

        var narrow = IntegerSemantics.TryGetNarrowEnumResultType(in facts, out var narrowType);
        if (narrow)
        {
            ArithmeticConversionsEmitter.AppendConversion(narrowType!, ref context);
        }

        using (narrow ? writer.Parentheses() : default)
        {
            writer.Append(kind switch
            {
                UnaryOperatorKind.Minus => "-",
                UnaryOperatorKind.Plus => "+",
                UnaryOperatorKind.BitwiseNegation => "~",
                _ => "!"
            });
            AppendValue(operand, ref context);
        }
    }

    /// <summary>
    /// Writes the lifted increment or decrement <paramref name="step"/> of <paramref name="node"/> on the
    /// <c>Nullable</c> <paramref name="operand"/>; returns whether it did.
    /// </summary>
    /// <remarks>
    /// <c>([&amp;]() { auto&amp;&amp; l = &lt;operand&gt;; auto old = l; l = old.HasValue ? R(&lt;step of old.Value&gt;) : R();
    /// return l; }())</c>: the location is found once, the old value is read before the store, and the store is made
    /// whether or not there is a value, as in Roslyn (<c>LocalRewriter_UnaryOperator</c>).
    /// </remarks>
    public static bool TryAppendStep(ExpressionSyntax node, ExpressionSyntax operand,
        IIncrementOrDecrementOperation step, ref TranspileContext context)
    {
        if (!step.IsLifted || step.OperatorMethod != null || step.Target.Type is not { } targetType)
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        var valueType = targetType.UnwrapNullable();
        var facts = new IntegerStepFacts(step.Kind == OperationKind.Increment, valueType, valueType, IsBuiltIn: true);
        var helper = IntegerSemantics.GetStepHelper(in facts, undo: false);
        var narrowing = IntegerSemantics.GetStepNarrowing(in facts);
        var isValueUsed = IntegerSemanticsEmitter.IsValueUsed(node, context.Query.SemanticModel);
        using var sequence = EvaluationOrder.BeginSequence(writer);
        var location = EvaluationOrder.DeclareLocation(ref context, operand);
        var old = EvaluationOrder.DeclareCopy(ref context, in location);
        EvaluationOrder.AppendLocation(ref context, in location);
        writer.Append(" = ");
        EvaluationOrder.AppendTempName(writer, old);
        writer.Append(".HasValue ? ");
        AppendResultType(targetType, ref context);
        using (writer.Parentheses())
        {
            if (narrowing != null)
            {
                ArithmeticConversionsEmitter.AppendConversion(narrowing, ref context);
            }

            AppendStepOperation(step.Kind == OperationKind.Increment, helper, old, ref context);
        }

        writer.Append(" : ");
        AppendResultType(targetType, ref context);
        writer.AppendLine("();");
        if (isValueUsed)
        {
            sequence.Return();
            if (step.IsPostfix)
            {
                EvaluationOrder.AppendTempName(writer, old);
            }
            else
            {
                EvaluationOrder.AppendLocation(ref context, in location);
            }
        }

        return true;
    }

    /// <summary>
    /// Writes the lifted compound assignment <paramref name="operation"/> (<c>p += q</c> of a <c>Nullable</c> target) of
    /// <paramref name="node"/>; returns whether it did.
    /// </summary>
    /// <remarks>
    /// <c>([&amp;]() { auto&amp;&amp; l = &lt;target&gt;; auto old = l; &lt;T&gt; r = &lt;value&gt;;
    /// l = (old.HasValue &amp; r.HasValue) ? R((T)&lt;operation on the values&gt;) : R(); return l; }())</c>: the target is
    /// found and read first, as C# does, and written whether or not there is a value.
    /// </remarks>
    public static bool TryAppendCompound(AssignmentExpressionSyntax node, ICompoundAssignmentOperation operation,
        ref TranspileContext context)
    {
        if (!operation.IsLifted || operation.OperatorMethod != null || operation.Target.Type is not { } targetType ||
            operation.Value.Type is not { } valueType || LiftedOperators.ClassifyOperand(operation.Value) is not { } value)
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        var kind = operation.OperatorKind;
        var targetValueType = targetType.UnwrapNullable();
        var isLogic = kind is BinaryOperatorKind.And or BinaryOperatorKind.Or &&
                      targetValueType.SpecialType == SpecialType.System_Boolean;
        var operatorType = IntegerSemantics.GetCompoundOperatorType(kind, targetValueType, valueType.UnwrapNullable()) is
            var special and not SpecialType.None
            ? context.Query.SemanticModel.Compilation.GetSpecialType(special)
            : targetValueType;
        var facts = new IntegerBinaryFacts(kind, operatorType, operatorType, IsBuiltIn: true,
            HasConstantValue: false, Left: null, Right: null);
        var helper = isLogic ? null : IntegerSemantics.GetBinaryHelper(in facts);
        var site = DivisorCheckEmitter.PlanSite(helper, node, ref context);
        var isValueUsed = IntegerSemanticsEmitter.IsValueUsed(node, context.Query.SemanticModel);
        var narrowing = operatorType.SpecialType == targetValueType.SpecialType ? null : targetValueType;

        using var sequence = EvaluationOrder.BeginSequence(writer);
        var location = EvaluationOrder.DeclareLocation(ref context, node.Left);
        var oldNumber = EvaluationOrder.DeclareCopy(ref context, in location);
        var old = new LiftedTemp(LiftedOperandKind.Nullable, oldNumber);
        var right = DeclareOperand(value, isLogic ? targetType : null, operation.Syntax, node, ref context);
        EvaluationOrder.AppendLocation(ref context, in location);
        writer.Append(" = ");
        if (isLogic)
        {
            AppendBooleanLogic(kind, old.Number, right.Number, ref context);
        }
        else if (right.Kind == LiftedOperandKind.NullConstant)
        {
            AppendResultType(targetType, ref context);
            writer.Append("()");
        }
        else
        {
            AppendHasValue(old, ref context);
            if (right.Kind == LiftedOperandKind.Nullable)
            {
                writer.Append(" & ");
                AppendHasValue(right, ref context);
            }

            writer.Append(" ? ");
            AppendResultType(targetType, ref context);
            using (writer.Parentheses())
            {
                if (narrowing != null)
                {
                    ArithmeticConversionsEmitter.AppendConversion(narrowing, ref context);
                }

                using (narrowing != null ? writer.Parentheses() : default)
                {
                    AppendOperation(node, kind, operatorType, old, right, in facts, helper, site, ref context);
                }
            }

            writer.Append(" : ");
            AppendResultType(targetType, ref context);
            writer.Append("()");
        }

        writer.AppendLine(";");
        if (isValueUsed)
        {
            sequence.Return();
            EvaluationOrder.AppendLocation(ref context, in location);
        }

        return true;
    }

    // __gsharp_add_i32(old.Value,1), or (old.Value+1)
    private static void AppendStepOperation(bool isIncrement, string? helper, int old, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (helper != null)
        {
            writer.Append(helper);
        }

        using (writer.Parentheses())
        {
            EvaluationOrder.AppendTempName(writer, old);
            writer.Append(".Value");
            writer.Append(helper != null ? "," : isIncrement ? "+" : "-");
            writer.Append('1');
        }
    }

    private static void AppendResultType(ITypeSymbol type, ref TranspileContext context) =>
        context.Emitter.Dialect.AppendType(ref context, type);

    // __gsharp_seq_<n>.HasValue
    private static void AppendHasValue(LiftedTemp operand, ref TranspileContext context)
    {
        EvaluationOrder.AppendTempName(context.Emitter.Writer, operand.Number);
        context.Emitter.Writer.Append(".HasValue");
    }

    // __gsharp_seq_<n>.Value, or __gsharp_seq_<n> for a value that was never wrapped
    private static void AppendValue(LiftedTemp operand, ref TranspileContext context)
    {
        EvaluationOrder.AppendTempName(context.Emitter.Writer, operand.Number);
        if (operand.Kind == LiftedOperandKind.Nullable)
        {
            context.Emitter.Writer.Append(".Value");
        }
    }

    private static string OperatorText(BinaryOperatorKind kind) => kind switch
    {
        BinaryOperatorKind.Add => "+",
        BinaryOperatorKind.Subtract => "-",
        BinaryOperatorKind.Multiply => "*",
        BinaryOperatorKind.Divide => "/",
        BinaryOperatorKind.Remainder => "%",
        BinaryOperatorKind.LeftShift => "<<",
        BinaryOperatorKind.RightShift or BinaryOperatorKind.UnsignedRightShift => ">>",
        BinaryOperatorKind.And => "&",
        BinaryOperatorKind.Or => "|",
        BinaryOperatorKind.ExclusiveOr => "^",
        BinaryOperatorKind.Equals => "==",
        BinaryOperatorKind.NotEquals => "!=",
        BinaryOperatorKind.LessThan => "<",
        BinaryOperatorKind.LessThanOrEqual => "<=",
        BinaryOperatorKind.GreaterThan => ">",
        BinaryOperatorKind.GreaterThanOrEqual => ">=",
        _ => throw new InvalidOperationException($"The lifted operator {kind} has no C++ operator.")
    };

    // The temporary of an operand: how it is read, and its number (-1 for a null constant)
    internal readonly record struct LiftedTemp(LiftedOperandKind Kind, int Number);
}
