using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles prefix unary expressions (<c>++x</c>, <c>--x</c>, <c>!x</c>, <c>~x</c>, <c>-x</c>, <c>+x</c>, and pointer indirection <c>*ptr</c>) into target dialect syntax.
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class PrefixUnaryExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<PrefixUnaryExpressionSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="PrefixUnaryExpressionTranspilerRule"/>.
    /// </summary>
    public PrefixUnaryExpressionTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(PrefixUnaryExpressionSyntax node, ref TranspileContext context)
    {
        // For pointers: *a
        if (node.IsKind(SyntaxKind.PointerIndirectionExpression))
        {
            context.Emitter.Writer.Append("*");
            context.Visitor.Visit(node.Operand);
            return;
        }

        // A user-defined operator has no C++ operator unless it is a macro, which its own rule expands (GSH0060)
        if (CallTargetEmitter.TryFailOperator(node, ref context))
        {
            return;
        }

        if ((node.IsKind(SyntaxKind.PreIncrementExpression) || node.IsKind(SyntaxKind.PreDecrementExpression)) &&
            PropertyAccessorCallEmitter.IsAccessorPropertyTarget(node.Operand, ref context))
        {
            // The getter, the step and the setter, in the C# order (#908)
            PropertyAccessorAssignment.TranspileStep(node, node.Operand, ref context);
            return;
        }

        // -2147483648 is int.MinValue in C#, but C++ negates the literal 2147483648, which does not fit int
        if (OperatorSpacing.IsNegatedNumericLiteral(node) &&
            context.Query.SemanticModel.GetSafeConstantValue(node) is { HasValue: true, Value: { } value } &&
            context.Query.SemanticModel.GetTypeSymbol(node) is { } type)
        {
            ConstantAtUseEmitter.Append(node, type, value, ref context);
            return;
        }

        // int and long negation and narrow, int and long ++ / -- wrap in C#; C++ leaves signed overflow undefined and
        // nvcc can keep the unnarrowed value of a raw narrow step (#722, #1079)
        var operation = context.Query.SemanticModel.GetSafeOperation(node);
        if (operation?.Syntax.RawKind == node.RawKind)
        {
            // A lifted operator (-p, ++p, !b of a Nullable) tests HasValue and operates on the value, as C# lowers it
            if (LiftedOperatorEmitter.TryAppendUnary(node, operation, ref context) ||
                (operation is IIncrementOrDecrementOperation liftedStep &&
                 LiftedOperatorEmitter.TryAppendStep(node, node.Operand, liftedStep, ref context)))
            {
                return;
            }

            // An integer constant is written as its value, as the binary operators write theirs
            if (IntegerSemanticsEmitter.TryAppendConstant(operation, node, ref context))
            {
                return;
            }

            if (operation is IUnaryOperation negation && IntegerSemantics.GetNegationHelper(negation) is { } helper)
            {
                IntegerSemanticsEmitter.AppendUnaryCall(helper, node.Operand, ref context);
                return;
            }

            if (operation is IIncrementOrDecrementOperation step &&
                IntegerSemanticsEmitter.GetIncrementHelper(step, node, ref context) is { } stepHelper)
            {
                IntegerSemanticsEmitter.AppendStep(step, node, node.Operand, stepHelper, ref context);
                return;
            }

            if (IntegerSemantics.TryGetNarrowEnumResultType(operation, out var narrowType))
            {
                ArithmeticConversionsEmitter.AppendConversion(narrowType, ref context);
                using (context.Emitter.Writer.Parentheses())
                {
                    OperatorSpacing.AppendOperator(node.OperatorToken.Text, node.Operand, ref context);
                    context.Visitor.Visit(node.Operand);
                }

                return;
            }
        }

        // -u negates a long in C#, an unsigned int in C++ (#671). The converted operand begins with '(' or is a literal,
        // so it cannot merge with the operator
        if (node.IsKind(
                SyntaxKind.UnaryMinusExpression, SyntaxKind.UnaryPlusExpression, SyntaxKind.BitwiseNotExpression) &&
            operation is IUnaryOperation unary && unary.Syntax.RawKind == node.RawKind &&
            ArithmeticConversions.TryGetPromotedType(unary, out var promoted))
        {
            context.Emitter.Writer.Append(node.OperatorToken.Text);
            ArithmeticConversionsEmitter.AppendOperand(unary.Operand, node.Operand, promoted, ref context);
            return;
        }

        OperatorSpacing.AppendOperator(node.OperatorToken.Text, node.Operand, ref context);
        context.Visitor.Visit(node.Operand);
    }
}
