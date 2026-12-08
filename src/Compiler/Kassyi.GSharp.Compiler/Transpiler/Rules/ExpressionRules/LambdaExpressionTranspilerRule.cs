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
                TranspileLambda(node, simpleLambda.Parameter, simpleLambda.Block, simpleLambda.ExpressionBody,
                    ref context);
                break;
            case ParenthesizedLambdaExpressionSyntax parenthesizedLambda:
                TranspileLambda(node, parenthesizedLambda.ParameterList, parenthesizedLambda.Block,
                    parenthesizedLambda.ExpressionBody, ref context);
                break;
            case AnonymousMethodExpressionSyntax anonymousMethod:
                TranspileLambda(node, anonymousMethod.ParameterList, anonymousMethod.Block, anonymousMethod.ExpressionBody,
                    ref context);
                break;
        }
    }

    private static void TranspileLambda(
        AnonymousFunctionExpressionSyntax node,
        SyntaxNode? parameterOrList,
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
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
            AppendParametersOfMissingList(node, ref context);
        }

        context.Emitter.Writer.Append(' ');

        LambdaTranspilerHelper.TranspileLambdaBody(ref context, block, expressionBody);
    }

    // An anonymous method without a parameter list ('delegate { ... }') has no signature of its own: it takes the
    // parameters of the delegate type it converts to and does not name them (Roslyn: Binder_Lambda, a missing parameter
    // list). The C++ lambda takes one unnamed 'auto' for each, so that the delegate type converts from it.
    private static void AppendParametersOfMissingList(AnonymousFunctionExpressionSyntax node, ref TranspileContext context)
    {
        var parameterCount = node is AnonymousMethodExpressionSyntax &&
                             context.Query.SemanticModel.GetConvertedTypeSymbol(node) is INamedTypeSymbol
                             {
                                 TypeKind: TypeKind.Delegate,
                                 DelegateInvokeMethod: { } invoke
                             }
            ? invoke.Parameters.Length
            : 0;
        using (context.Emitter.Writer.Parentheses())
        {
            for (var i = 0; i < parameterCount; i++)
            {
                context.Emitter.Writer.AppendIf(i > 0, ", ");
                context.Emitter.Writer.Append("auto");
            }
        }
    }
}
