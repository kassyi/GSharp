using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles postfix unary expressions (<c>x++</c>, <c>x--</c>, <c>x!</c>) into target dialect syntax.
/// </summary>
/// <remarks>
/// <para>
/// The null-forgiving operator <c>x!</c> only tells the C# compiler that <c>x</c> is not null; it has no run-time
/// meaning (C# spec §12.8.9), so only the operand is written (#880).
/// </para>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class PostfixUnaryExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<PostfixUnaryExpressionSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="PostfixUnaryExpressionTranspilerRule"/>.
    /// </summary>
    public PostfixUnaryExpressionTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(PostfixUnaryExpressionSyntax node, ref TranspileContext context)
    {
        if (node.IsKind(SyntaxKind.SuppressNullableWarningExpression))
        {
            context.Visitor.Visit(node.Operand);
            return;
        }

        // A user-defined ++ or -- has no C++ operator (GSH0060)
        if (CallTargetEmitter.TryFailOperator(node, ref context))
        {
            return;
        }

        if ((node.IsKind(SyntaxKind.PostIncrementExpression) || node.IsKind(SyntaxKind.PostDecrementExpression)) &&
            PropertyAccessorCallEmitter.IsAccessorPropertyTarget(node.Operand, ref context))
        {
            // The getter, the step and the setter, in the C# order (#908)
            PropertyAccessorAssignment.TranspileStep(node, node.Operand, ref context);
            return;
        }

        // A lifted ++ / -- (p++ of a Nullable) tests HasValue and steps the value, as C# lowers it
        if (context.Query.SemanticModel.GetSafeOperation(node) is IIncrementOrDecrementOperation liftedStep &&
            liftedStep.Syntax.RawKind == node.RawKind &&
            LiftedOperatorEmitter.TryAppendStep(node, node.Operand, liftedStep, ref context))
        {
            return;
        }

        // Narrow, int and long ++ / -- wrap in C#; C++ leaves signed overflow undefined and nvcc can keep the
        // unnarrowed value of a raw narrow step (#722, #1079)
        if (context.Query.SemanticModel.GetSafeOperation(node) is IIncrementOrDecrementOperation step &&
            step.Syntax.RawKind == node.RawKind &&
            IntegerSemanticsEmitter.GetIncrementHelper(step, node, ref context) is { } helper)
        {
            IntegerSemanticsEmitter.AppendStep(step, node, node.Operand, helper, ref context);
            return;
        }

        context.Visitor.Visit(node.Operand);
        context.Emitter.Writer.Append(node.OperatorToken.Text);
    }
}
