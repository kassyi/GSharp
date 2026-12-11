using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionInterceptors;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles C# binary expressions (arithmetic, logical, bitwise, comparison, and null-coalescing <c>??</c>) into target dialect operations.
/// </summary>
/// <remarks>
/// <para>
/// Null-coalescing expressions (<c>??</c>) are lowered into immediately invoked C++ lambdas with temporary value binding.
/// </para>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class BinaryExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<BinaryExpressionSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="BinaryExpressionTranspilerRule"/>.
    /// </summary>
    public BinaryExpressionTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(BinaryExpressionSyntax node, ref TranspileContext context)
    {
        if (node.Kind() is SyntaxKind.IsExpression or SyntaxKind.AsExpression)
        {
            TranspileTypeTest(node, ref context);
            return;
        }

        if (node.IsKind(SyntaxKind.CoalesceExpression))
        {
            NullRepresentationEmitter.AppendCoalesce(node.Left, node.Right, ref context,
                context.Query.SemanticModel.GetTypeSymbol(node));
            return;
        }

        // A delegate on the device is a closure or a function pointer, which nullptr is not comparable with
        if (DelegateNullCheck.GetNullTestOperand(node, context.Query.SemanticModel) is { } testedDelegate)
        {
            NullRepresentationEmitter.AppendDelegateNullTest(testedDelegate, node.IsKind(SyntaxKind.EqualsExpression),
                ref context);
            return;
        }

        if (NullRepresentation.GetNullTestOperand(node, context.Query.SemanticModel) is { } tested)
        {
            NullRepresentationEmitter.AppendNullTest(tested, node.IsKind(SyntaxKind.EqualsExpression), ref context);
            return;
        }

        // Two strings that are not both constants compare as views of UTF-16 code units (a comparison of two constants is
        // the bool C# folds it to, written below)
        if (!context.Query.SemanticModel.GetSafeConstantValue(node).HasValue &&
            DeviceStringEmitter.TryAppendEquality(node, ref context))
        {
            return;
        }

        // A user-defined operator has no C++ operator unless it is a macro, which its own rule expands (GSH0060)
        if (CallTargetEmitter.TryFailOperator(node, ref context))
        {
            return;
        }

        var operation = GetOperation(node, ref context);
        if (TryAppendConstant(operation, node, ref context))
        {
            return;
        }

        // Operands that interfere are evaluated into temporaries in the C# order
        if (PlanSequence(node, operation, ref context) is { } sequenced)
        {
            TranspileSequenced(node, sequenced, ref context);
            return;
        }

        // A floating-point remainder, which C++ has no operator for, is fmod of the operands converted to its type (#727)
        if (operation is { Type: { } remainderType } && FloatingPointRemainder.GetHelper(operation) is { } remainder)
        {
            TranspileRemainder(operation, node, remainder, remainderType, ref context);
            return;
        }

        // int and long arithmetic that C++ leaves undefined goes through the Prelude (#722), and so does a division
        // whose divisor may be 0 or -1, with the place of its check (#718); a call leaves the order of its arguments
        // unspecified, so interfering operands go through temporaries
        if (operation != null && IntegerSemantics.GetBinaryHelper(operation) is { } helper)
        {
            var site = DivisorCheckEmitter.PlanSite(helper, node, ref context);
            IntegerSemanticsEmitter.AppendCall(helper, node.Left, node.Right, site, ref context);
            return;
        }

        // A shift that stays a C++ operator uses the low bits of its count (C# spec §12.11); >>> of an unsigned type is >>
        if (operation != null && IntegerSemantics.GetShiftMask(operation) is var mask and not 0)
        {
            context.Visitor.Visit(node.Left);
            context.Emitter.Writer.Append(node.IsKind(SyntaxKind.LeftShiftExpression) ? "<<" : ">>");
            IntegerSemanticsEmitter.AppendShiftCount(operation.RightOperand, node.Right, mask, ref context);
            return;
        }

        // C++ has no >>>; every integer type, nint and nuint included, is handled above
        if (node.IsKind(SyntaxKind.UnsignedRightShiftExpression))
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node, node.Kind().ToString());
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return;
        }

        // The operators that C++ leaves unsequenced are also the ones whose operands C# promotes together
        var promotion = IsUnsequencedInCpp(node) ? GetPromotion(operation) : null;
        var narrowEnumType = IntegerSemantics.TryGetNarrowEnumResultType(operation, out var narrowType) ? narrowType : null;

        if (narrowEnumType != null)
        {
            ArithmeticConversionsEmitter.AppendConversion(narrowEnumType, ref context);
            using (context.Emitter.Writer.Parentheses())
            {
                context.Visitor.Visit(node.Left);
                AppendOperator(node, node.Right, ref context);
                context.Visitor.Visit(node.Right);
            }

            return;
        }

        if (promotion is var (promoted, type))
        {
            // A converted operand begins with '(': the operator needs no space before it
            ArithmeticConversionsEmitter.AppendOperand(promoted.LeftOperand, node.Left, type, ref context);
            AppendOperator(node, ArithmeticConversions.IsConverted(promoted.RightOperand, type) ? null : node.Right,
                ref context);
            ArithmeticConversionsEmitter.AppendOperand(promoted.RightOperand, node.Right, type, ref context);
            return;
        }

        context.Visitor.Visit(node.Left);
        AppendOperator(node, node.Right, ref context);
        context.Visitor.Visit(node.Right);
    }

    // x is T and x as T are decided by the static types where C# decides them without a run-time type (TypeTests)
    private static void TranspileTypeTest(BinaryExpressionSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;

        // x is K where K is a constant: a name Roslyn binds as a constant pattern, which is a comparison, not a type test
        if (node.IsKind(SyntaxKind.IsExpression) &&
            ConstantPatternTest.TryPlanIsConstant(node, model, out var constantPlan))
        {
            if (constantPlan.Form == ConstantPatternForm.Unsupported)
            {
                context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node,
                    GpuCodeConstraints.ConstantPatternInputNotSupported);
                context.Visitor.AppendUnsupportedPlaceholder(node);
                return;
            }

            ConstantPatternTest.AppendTest(in constantPlan, node.Left, ref context);
            return;
        }

        var plan = TypeTests.Plan(
            node.IsKind(SyntaxKind.AsExpression),
            model.GetTypeSymbol(node.Left),
            model.GetTypeSymbol(node.Right),
            model.Compilation);
        if (TypeTests.TryAppend(in plan, node.Left, ref context))
        {
            return;
        }

        context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node, TypeTests.RuntimeTypeNeeded);
        context.Visitor.AppendUnsupportedPlaceholder(node);
    }

    // An integer constant is written as its value: C# folds a constant shift with the masked count (3 << 33 is 6),
    // which C++ leaves undefined (#722). A comparison of constant strings (nameof(T) == "T") is the bool C# folds it
    // to: a string has no device form
    private static bool TryAppendConstant(IBinaryOperation? operation, BinaryExpressionSyntax node,
        ref TranspileContext context)
    {
        if (IntegerSemanticsEmitter.TryAppendConstant(operation, node, ref context))
        {
            return true;
        }

        // A floating-point division by a constant zero is the value C# folds it to (an infinity or NaN): MSVC rejects
        // a constant division by zero (C2124), and the operator would give the same IEEE value at run time
        if (operation is
            {
                OperatorKind: BinaryOperatorKind.Divide,
                ConstantValue: { HasValue: true } folded,
                Type: { SpecialType: SpecialType.System_Single or SpecialType.System_Double } floatType,
                RightOperand.ConstantValue: { HasValue: true, Value: { } divisor }
            } &&
            Convert.ToDouble(divisor, CultureInfo.InvariantCulture) == 0)
        {
            ConstantAtUseEmitter.Append(node, floatType, folded.Value, ref context);
            return true;
        }

        if (operation is not { ConstantValue: { HasValue: true, Value: bool value }, Type: { } type } ||
            !GpuCodeConstraints.IsString(operation.LeftOperand.Type))
        {
            return false;
        }

        ConstantAtUseEmitter.Append(node, type, value, ref context);
        return true;
    }

    // The bound operation. It must come from a node of the same kind: a lowered node is mapped back to the user's source
    // by span
    private static IBinaryOperation? GetOperation(BinaryExpressionSyntax node, ref TranspileContext context) =>
        context.Query.SemanticModel.GetSafeOperation(node) is IBinaryOperation operation &&
        operation.Syntax.RawKind == node.RawKind
            ? operation
            : null;

    // The bound operation and the type C# converts its operands to, when C++ would convert them to another one (#671)
    private static (IBinaryOperation Operation, ITypeSymbol Type)? GetPromotion(IBinaryOperation? operation) =>
        operation != null && ArithmeticConversions.TryGetPromotedType(operation, out var type)
            ? (operation, type)
            : null;

    // <right> is what follows the operator: the operand itself, or null for the name of a temporary
    private static void AppendOperator(BinaryExpressionSyntax node, ExpressionSyntax? right, ref TranspileContext context)
    {
        var opText = node.OperatorToken.Text;
        if (opText.Length > 0 && char.IsLetter(opText[0]))
        {
            context.Emitter.Writer.Append($" {opText} ");
        }
        else if (right != null)
        {
            OperatorSpacing.AppendOperator(opText, right, ref context);
        }
        else
        {
            context.Emitter.Writer.Append(opText);
        }
    }

    // [WHY] C# evaluates the left operand first (C# spec §12.4.1); C++ leaves the operands of the arithmetic, comparison
    // and bitwise operators unsequenced. <<, >> (C++17 [expr.shift]), &&, || and ?? (emitted in order) keep the C# order;
    // is and as have a type on the right; >>> is a Prelude call or >>, both handled before.
    private static bool IsUnsequencedInCpp(BinaryExpressionSyntax node) =>
        !node.IsKind(SyntaxKind.LeftShiftExpression) &&
        !node.IsKind(SyntaxKind.RightShiftExpression) &&
        !node.IsKind(SyntaxKind.UnsignedRightShiftExpression) &&
        !node.IsKind(SyntaxKind.LogicalAndExpression) &&
        !node.IsKind(SyntaxKind.LogicalOrExpression) &&
        !node.IsKind(SyntaxKind.IsExpression) &&
        !node.IsKind(SyntaxKind.AsExpression);

    // The left operand changes what the right one reads, or the other way round (#608), or both run a check
    private static bool OperandsInterfere(BinaryExpressionSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        return EvaluationOrder.LastSequencedOperand(
            [ExpressionEffects.Of(node.Left, model), ExpressionEffects.Of(node.Right, model)]) >= 0;
    }

    // How a binary expression whose operands interfere is written once its operands are in temporaries
    private enum SequencedForm
    {
        // <left> <op> <right>, with the promotion or the narrow enum conversion of the operator
        Operator,

        // <helper>(<left>,<right>[,<site>])
        Call,

        // fmod(<left>,<right>), each temporary declared as the type of the operation
        Remainder
    }

    // The form of a binary expression whose operands interfere. <Type> is the type of the operation for a remainder
    // and the type C# converts the operands to for a promoted operator. <Left> and <Right> are the plans of the operands
    // that are written in the same sequence, null for an operand that is evaluated in the initializer of its temporary:
    // the whole tree is decided before the lambda is opened. The error site is planned when the operands are declared,
    // not here, so that the sites are numbered in the order the expressions are visited.
    private sealed record SequencedBinary(
        SequencedForm Form,
        string? Function = null,
        IBinaryOperation? Operation = null,
        ITypeSymbol? Type = null,
        ITypeSymbol? NarrowEnumType = null,
        NullCheckSite? Site = null,
        SequencedBinary? Left = null,
        SequencedBinary? Right = null);

    // The form node is written in when its operands interfere, or null when they are written in place. It follows the
    // order of the decisions of Transpile that come after the operands are known to be written by this rule: a
    // remainder, an integer helper, then an operator that C++ leaves unsequenced (a shift keeps the C# order, and >>>
    // is written by Transpile)
    private static SequencedBinary? PlanSequence(BinaryExpressionSyntax node, IBinaryOperation? operation,
        ref TranspileContext context) =>
        PlanForm(node, operation, ref context) is { } form
            ? form with
            {
                Left = PlanOperand(node.Left, ref context),
                Right = PlanOperand(node.Right, ref context)
            }
            : null;

    private static SequencedBinary? PlanForm(BinaryExpressionSyntax node, IBinaryOperation? operation,
        ref TranspileContext context)
    {
        if (operation is { Type: { } remainderType } && FloatingPointRemainder.GetHelper(operation) is { } remainder)
        {
            return OperandsInterfere(node, ref context)
                ? new SequencedBinary(SequencedForm.Remainder, remainder, operation, remainderType)
                : null;
        }

        if (operation != null && IntegerSemantics.GetBinaryHelper(operation) is { } helper)
        {
            return OperandsInterfere(node, ref context) ? new SequencedBinary(SequencedForm.Call, helper) : null;
        }

        if (operation != null && IntegerSemantics.GetShiftMask(operation) is not 0 ||
            node.IsKind(SyntaxKind.UnsignedRightShiftExpression) || !IsUnsequencedInCpp(node) ||
            !OperandsInterfere(node, ref context))
        {
            return null;
        }

        var narrowEnumType = IntegerSemantics.TryGetNarrowEnumResultType(operation, out var narrowType) ? narrowType : null;
        return GetPromotion(operation) is var (promoted, type)
            ? new SequencedBinary(SequencedForm.Operator, null, promoted, type, narrowEnumType)
            : new SequencedBinary(SequencedForm.Operator, NarrowEnumType: narrowEnumType);
    }

    // The plan of an operand that is itself a sequenced binary expression, or null when the operand is declared as it
    // is. The conditions are those under which Transpile reaches PlanSequence without having written the node, and
    // they are read without writing or reporting anything.
    private static SequencedBinary? PlanOperand(ExpressionSyntax operand, ref TranspileContext context)
    {
        if (operand.UnwrapParenthesesAndNullForgiving() is not BinaryExpressionSyntax inner ||
            inner.Kind() is SyntaxKind.IsExpression or SyntaxKind.AsExpression or SyntaxKind.CoalesceExpression ||
            IsIntercepted(operand, ref context))
        {
            return null;
        }

        var model = context.Query.SemanticModel;
        if (NullRepresentation.GetNullTestOperand(inner, model) != null ||
            model.GetSafeConstantValue(inner).HasValue ||
            GpuCodeConstraints.GetUserDefinedOperator(inner, model) != null ||
            (inner.IsKind(SyntaxKind.EqualsExpression) || inner.IsKind(SyntaxKind.NotEqualsExpression)) &&
            GpuCodeConstraints.IsString(model.GetConvertedTypeSymbol(inner.Left)) &&
            GpuCodeConstraints.IsString(model.GetConvertedTypeSymbol(inner.Right)))
        {
            return null;
        }

        var operation = GetOperation(inner, ref context);
        if (operation is { ConstantValue.HasValue: true } || IntegerSemantics.GetConstant(operation) != null ||
            PlanSequence(inner, operation, ref context) is not { } plan)
        {
            return null;
        }

        return plan;
    }

    // Whether an expression interceptor would write the operand, or one of the parentheses and null-forgiving operators
    // around the inner binary expression, instead of the rule of the expression: a flattened operand does not go
    // through Visit, so such an operand is declared as it is
    private static bool IsIntercepted(ExpressionSyntax operand, ref TranspileContext context)
    {
        for (var node = operand; ; node = node is ParenthesizedExpressionSyntax parenthesized
                 ? parenthesized.Expression
                 : ((PostfixUnaryExpressionSyntax)node).Operand)
        {
            if (UserDefinedConversionHelper.HasImplicitConversion(node, ref context) ||
                SpilledExpressionInterceptor.TryGetSpilled(node, in context, out _))
            {
                return true;
            }

            if (node is not (ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax))
            {
                return false;
            }
        }
    }

    // ([&]() { auto __gsharp_seq_0 = <left>; auto __gsharp_seq_1 = <right>; return __gsharp_seq_0 <op> __gsharp_seq_1; }())
    // auto keeps the C++ type of each operand, so the operator promotes them as it would in place. Where C# promotes
    // them to another type (#671), the temporaries are converted where they are used: (long long)__gsharp_seq_0
    // The helper of an integer operation is called on the temporaries (__gsharp_div_i32(__gsharp_seq_0,__gsharp_seq_1,<site>)),
    // and a floating-point remainder declares them as the type of the operation and calls fmod on them.
    private static void TranspileSequenced(BinaryExpressionSyntax node, SequencedBinary plan, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using var sequence = EvaluationOrder.BeginSequence(writer);
        plan = PlanSite(node, plan, ref context);
        var (left, right) = DeclareOperands(node, plan, ref context);
        sequence.Return();
        AppendCombination(node, plan, left, right, ref context);
    }

    // The integer helper plans the site of its error check when the expression is visited
    private static SequencedBinary PlanSite(BinaryExpressionSyntax node, SequencedBinary plan, ref TranspileContext context) =>
        plan is { Form: SequencedForm.Call, Function: { } helper }
            ? plan with { Site = DivisorCheckEmitter.PlanSite(helper, node, ref context) }
            : plan;

    private static (int Left, int Right) DeclareOperands(BinaryExpressionSyntax node, SequencedBinary plan,
        ref TranspileContext context)
    {
        var type = plan.Form == SequencedForm.Remainder ? plan.Type : null;
        var left = DeclareOperand(node.Left, plan.Left, type, ref context);
        var right = DeclareOperand(node.Right, plan.Right, type, ref context);
        return (left, right);
    }

    // An operand that is itself a sequenced binary expression has its temporaries declared here, in the same sequence,
    // and the temporary of the operand takes the combination of the inner ones: the sequence does not nest one lambda
    // per operator. Any other operand is evaluated in the initializer of its temporary.
    // The flattened operand does not go through Visit, so the expression interceptors (ImplicitConversionInterceptor,
    // SpilledExpressionInterceptor) do not run for it: PlanOperand plans no operand that one of them would act on
    // (IsIntercepted).
    private static int DeclareOperand(ExpressionSyntax operand, SequencedBinary? plan, ITypeSymbol? type,
        ref TranspileContext context)
    {
        if (plan is null)
        {
            return EvaluationOrder.DeclareTemp(ref context, operand, reference: false, type);
        }

        var inner = (BinaryExpressionSyntax)operand.UnwrapParenthesesAndNullForgiving();
        plan = PlanSite(inner, plan, ref context);
        var (left, right) = DeclareOperands(inner, plan, ref context);
        var temp = EvaluationOrder.BeginDeclaration(ref context, type);
        AppendCombination(inner, plan, left, right, ref context);
        context.Emitter.Writer.AppendLine(";");
        return temp;
    }

    // What follows return: the expression over the temporaries <left> and <right>
    private static void AppendCombination(BinaryExpressionSyntax node, SequencedBinary plan, int left, int right,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (plan.Form != SequencedForm.Operator)
        {
            writer.Append(plan.Function);
            using (writer.Parentheses())
            {
                EvaluationOrder.AppendTempName(writer, left);
                writer.Append(',');
                EvaluationOrder.AppendTempName(writer, right);
                NullCheckSiteWriter.AppendSiteArgument(writer, plan.Site);
            }

            return;
        }

        if (plan.NarrowEnumType != null)
        {
            ArithmeticConversionsEmitter.AppendConversion(plan.NarrowEnumType, ref context);
            using (writer.Parentheses())
            {
                EvaluationOrder.AppendTempName(writer, left);
                AppendOperator(node, right: null, ref context);
                EvaluationOrder.AppendTempName(writer, right);
            }

            return;
        }

        if (plan.Operation != null && plan.Type != null)
        {
            AppendTemp(left, plan.Operation.LeftOperand, plan.Type, ref context);
            AppendOperator(node, right: null, ref context);
            AppendTemp(right, plan.Operation.RightOperand, plan.Type, ref context);
            return;
        }

        EvaluationOrder.AppendTempName(writer, left);
        AppendOperator(node, right: null, ref context);
        EvaluationOrder.AppendTempName(writer, right);
    }

    // fmodf(<left>,<right>) with each operand converted to the type of the operation, as C# converts it: fmod of CUDA
    // and of the C++ library is a host-only template for operands of two types. Operands that interfere are declared
    // as temporaries of that type first (TranspileSequenced).
    private static void TranspileRemainder(IBinaryOperation operation, BinaryExpressionSyntax node, string remainder,
        ITypeSymbol type, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.Append(remainder);
        using (writer.Parentheses())
        {
            ArithmeticConversionsEmitter.AppendOperand(operation.LeftOperand, node.Left.UnwrapParentheses(),
                type, ref context);
            writer.Append(',');
            ArithmeticConversionsEmitter.AppendOperand(operation.RightOperand,
                node.Right.UnwrapParentheses(), type, ref context);
        }
    }

    // __gsharp_seq_<temp>, converted to <type> when the operand it holds has another C# type
    private static void AppendTemp(int temp, IOperation operand, ITypeSymbol type, ref TranspileContext context)
    {
        if (ArithmeticConversions.IsConverted(operand, type))
        {
            ArithmeticConversionsEmitter.AppendConversion(type, ref context);
        }

        EvaluationOrder.AppendTempName(context.Emitter.Writer, temp);
    }
}
