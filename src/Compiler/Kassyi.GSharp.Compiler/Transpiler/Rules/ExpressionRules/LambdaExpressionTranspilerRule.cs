namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;/// <summary>
/// Transpiles anonymous function syntax nodes (simple lambdas, parenthesized lambdas, and anonymous methods)
/// into target dialect C++ capture-by-reference lambdas (<c>[&amp;](...) { ... }</c>).
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class LambdaExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<AnonymousFunctionExpressionSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="LambdaExpressionTranspilerRule"/>.
    /// </summary>
    public LambdaExpressionTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(AnonymousFunctionExpressionSyntax node, ref TranspileContext context)
    {
        // An expression tree is a graph of objects on the heap, which device code cannot build
        if (GpuCodeConstraints.IsExpressionTreeLambda(node, context.Query.SemanticModel))
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.ExpressionTreeLambda);
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return;
        }

        switch (node)
        {
            case SimpleLambdaExpressionSyntax simpleLambda:
                TranspileLambda(simpleLambda.Parameter, simpleLambda.Block, simpleLambda.ExpressionBody, simpleLambda,
                    ref context);
                break;
            case ParenthesizedLambdaExpressionSyntax parenthesizedLambda:
                TranspileLambda(parenthesizedLambda.ParameterList, parenthesizedLambda.Block,
                    parenthesizedLambda.ExpressionBody, parenthesizedLambda, ref context);
                break;
            case AnonymousMethodExpressionSyntax anonymousMethod:
                TranspileLambda(anonymousMethod.ParameterList, anonymousMethod.Block, anonymousMethod.ExpressionBody,
                    anonymousMethod, ref context);
                break;
        }
    }

    private static void TranspileLambda(
        SyntaxNode? parameterOrList,
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        AnonymousFunctionExpressionSyntax lambda,
        ref TranspileContext context)
    {
        var plan = LambdaCapture.Create(block, expressionBody);
        LambdaCapture.Append(context.Emitter.Writer, plan);

        if (parameterOrList != null)
        {
            if (parameterOrList is ParameterSyntax parameter)
            {
                // Simple lambda has no parentheses around its single parameter
                using (context.Emitter.Writer.Parentheses())
                {
                    context.Visitor.Visit(parameter);
                }
            }
            else
            {
                context.Visitor.Visit(parameterOrList);
            }
        }
        else
        {
            context.Emitter.Writer.Append("()");
        }

        context.Emitter.Writer.Append(' ');

        LambdaTranspilerHelper.TranspileLambdaBody(
            ref context,
            block,
            expressionBody,
            keepsDefinitionGuards: LambdaCallSites.KeepsDefinitionGuards(lambda, context.Query.SemanticModel));
    }
}
