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

        AppendResultType(node, block, expressionBody, ref context);
        context.Emitter.Writer.Append(' ');

        LambdaTranspilerHelper.TranspileLambdaBody(ref context, block, expressionBody);
    }

    /// <summary>
    /// Writes the type of a parameter written without one (<c>x =&gt; x / 2</c>): the parameter type of the <c>Invoke</c> of
    /// the delegate type the lambda converts to, which is what C# gives the parameter. On the device a closure is the
    /// delegate itself, so a closure that takes <c>auto</c> takes the type of the argument written at the call
    /// (<c>h(3)</c> of a <c>Func&lt;float, float&gt;</c> would divide integers). The CPU paths call it through
    /// <c>std::function</c>, which converts the argument. Stays <c>auto</c> where the type has no C++ spelling to write
    /// (a delegate type is a closure, a type parameter is not known). The type is written as a parameter of that type is
    /// (<c>string s</c> is the string view, not the type name of <c>string</c>).
    /// </summary>
    internal static void AppendImplicitParameterType(ParameterSyntax node, ref TranspileContext context)
    {
        if (context.Emitter.Dialect.IsCuda &&
            context.Query.SemanticModel.GetDeclaredSymbol<IParameterSymbol>(node) is
            {
                RefKind: RefKind.None,
                Type: { TypeKind: not (TypeKind.Delegate or TypeKind.TypeParameter or TypeKind.Error) } type
            } parameter)
        {
            MethodSignatureTranspiler.WriteParameterDeclaration(node, type, parameter, ref context);
            return;
        }

        context.Emitter.Writer.Append("auto");
    }

    // The result of a delegate is the result type of its Invoke. A closure on the device is the delegate itself (no
    // std::function converts what it returns), so a lambda whose body has another type, such as x => 3 for a
    // Func<int, float>, writes that result type: '[&](int x) -> float { return 3; }'. Without it a call of the closure
    // gives the type of the body, and 3 / 2 is an integer division.
    private static void AppendResultType(
        AnonymousFunctionExpressionSyntax node,
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda ||
            context.Query.SemanticModel.GetConvertedTypeSymbol(node) is not INamedTypeSymbol
            {
                TypeKind: TypeKind.Delegate,
                DelegateInvokeMethod: { RefKind: RefKind.None, ReturnsVoid: false, ReturnType: { } result }
            } ||
            result.TypeKind is TypeKind.Delegate or TypeKind.TypeParameter or TypeKind.Error ||
            !BodyTypeDiffers(block, expressionBody, result, context.Query.SemanticModel))
        {
            return;
        }

        context.Emitter.Writer.Append(" -> ");
        context.Emitter.Dialect.AppendType(ref context, result);
    }

    // Whether a returned value (or the expression body) has a type other than the result type of the delegate
    private static bool BodyTypeDiffers(
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        ITypeSymbol result,
        SemanticModel model)
    {
        if (expressionBody is not null)
        {
            return !SymbolEqualityComparer.Default.Equals(model.GetTypeSymbol(expressionBody), result);
        }

        if (block is null)
        {
            return false;
        }

        foreach (var child in block.DescendantNodes(
                     static n => n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax))
        {
            if (child is ReturnStatementSyntax { Expression: { } value } &&
                !SymbolEqualityComparer.Default.Equals(model.GetTypeSymbol(value), result))
            {
                return true;
            }
        }

        return false;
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
