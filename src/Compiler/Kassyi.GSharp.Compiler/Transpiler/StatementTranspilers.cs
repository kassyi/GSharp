namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>Transpiles the if statement and the local function statement to CUDA C++.</summary>
internal static class StatementTranspilers
{
    /// <summary>
    /// Transpiles a C# local function into a C++ auto lambda expression.
    /// </summary>
    // auto <name> = <capture>(<parameters>) -> <return type> { <body> };
    public static void TranspileLocalFunctionStatement(LocalFunctionStatementSyntax node, ref TranspileContext context)
    {
        // An extern local function ([DllImport]) has no body to run: the lambda would have none either
        if (node.Modifiers.IndexOf(SyntaxKind.ExternKeyword) is var externIndex and >= 0)
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node.Modifiers[externIndex].GetLocation(),
                GpuCodeConstraints.ExternLocalFunction);
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return;
        }

        context.Emitter.Writer.Append("auto ");
        CppNameResolver.AppendDeclaredName(node, node.Identifier, ref context);
        context.Emitter.Writer.Append(" = ");
        var plan = LambdaCapture.Create(node.Body, node.ExpressionBody?.Expression);
        LambdaCapture.Append(context.Emitter.Writer, plan);
        var method = context.Query.SemanticModel.GetDeclaredSymbol<IMethodSymbol>(node);
        // A local function that reaches Warp.ActiveMask() takes the iteration mask as its last parameter, as a device
        // function does; its body then names its own
        var takesIterationMask = method != null && IterationMaskEmitter.Takes(method, ref context);
        if (takesIterationMask)
        {
            IterationMaskEmitter.AppendParameterList(node.ParameterList, ref context);
        }
        else
        {
            context.Visitor.Visit(node.ParameterList);
        }

        context.Emitter.Writer.Append(' ');
        RefLocals.AppendReferenceReturn(method, ref context);

        var previousMaskInScope = context.Emitter.IterationMaskInScope;
        context.Emitter.IterationMaskInScope |= takesIterationMask;
        try
        {
            LambdaTranspilerHelper.TranspileLambdaBody(ref context, node.Body, node.ExpressionBody?.Expression);
        }
        finally
        {
            context.Emitter.IterationMaskInScope = previousMaskInScope;
        }

        context.Emitter.Writer.AppendLine(";");
    }

    /// <summary>
    /// Transpiles an if-else control-flow statement, hoisting inline declarations from the condition.
    /// </summary>
    public static void TranspileIfStatement(IfStatementSyntax node, ref TranspileContext context)
    {
        StatementPrelude.Emit(node.Condition, ref context);
        context.Emitter.Writer.Append("if");
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(node.Condition);
        }

        context.Emitter.Writer.AppendLine();
        context.Visitor.VisitStatementOrBlock(node.Statement);

        if (node.Else == null)
        {
            return;
        }

        context.Emitter.Writer.AppendLine("else");
        context.Visitor.VisitStatementOrBlock(node.Else.Statement);
    }
}
