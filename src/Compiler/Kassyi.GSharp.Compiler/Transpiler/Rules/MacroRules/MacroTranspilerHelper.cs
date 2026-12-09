namespace Kassyi.GSharp.Compiler.Transpiler.Rules.MacroRules;

/// <summary>
/// Provides shared helper utilities and scope managers for GPU macro transpilation rules.
/// </summary>
internal static class MacroTranspilerHelper
{
    /// <summary>
    /// Manages scoped variable overrides for expanded GPU macro iterations and lambda parameters.
    /// </summary>
    public readonly ref struct MacroScope
    {
        private readonly OverrideScopeStack _stack;
        public readonly string ParamName;

        /// <summary>The loop parameter, whose references alone the iteration value replaces.</summary>
        public readonly IParameterSymbol? ParamSymbol;

        private readonly int _cookie;

        public MacroScope(
            ref TranspileContext context,
            ParameterSyntax param,
            ParameterSyntax? contextParam,
            ExpressionSyntax? contextArgExpr)
        {
            var model = context.Query.SemanticModel;
            _stack = context.Emitter.LocalVariableOverrides;
            ParamName = param.Identifier.Text;
            ParamSymbol = model.GetDeclaredSymbol<IParameterSymbol>(param);
            _cookie = _stack.Count;

            if (contextParam != null && contextArgExpr != null)
            {
                context.Emitter.PushOverrideScope(
                    contextParam.Identifier.Text,
                    new OverrideValue(contextArgExpr),
                    model.GetDeclaredSymbol<IParameterSymbol>(contextParam)
                );
            }
        }

        public void Dispose() => _stack.Pop(_cookie);
    }

    public static bool TryBeginMacroScope(
        InvocationExpressionSyntax invocation,
        LambdaExpressionSyntax lambdaExpr,
        GpuMacroCall call,
        SeparatedSyntaxList<ArgumentSyntax> args,
        ref TranspileContext context,
        string macroName,
        out MacroScope scope)
    {
        scope = default;
        if (GpuCodeConstraints.GetMacroLoopParameter(lambdaExpr, call.HasContext) is not
            { Identifier.Text.Length: > 0 } param)
        {
            context.Reporter.Fail(GSharpDiagnostics.MacroLambdaRequiresParameter, invocation, macroName);
            return false;
        }

        ParameterSyntax? contextParam = null;
        ExpressionSyntax? contextArgExpr = null;
        if (call.GetContext(args) is { } contextArgument &&
            lambdaExpr is ParenthesizedLambdaExpressionSyntax parenLambda)
        {
            contextParam = parenLambda.ParameterList.Parameters[0];
            contextArgExpr = contextArgument;
        }

        scope = new MacroScope(ref context, param, contextParam, contextArgExpr);
        return true;
    }

    /// <summary>
    /// Writes the body of <paramref name="macroCall"/> in place. A read of <c>Warp.ActiveMask()</c> in it is keyed by the
    /// loops that hold the macro call and by the loops of the body (<see cref="NestedIterationPlan"/>).
    /// </summary>
    public static void EmitUnrolledBody(
        ref TranspileContext context,
        InvocationExpressionSyntax macroCall,
        SyntaxNode rewrittenBody)
    {
        var prefix = NestedIterationPlan.PrefixOfMacroBody(macroCall, ref context);
        NestedIterationPlan.WriteWithPlan(
            rewrittenBody,
            prefix,
            ref context,
            rewrittenBody,
            static (ref TranspileContext inner, SyntaxNode body) =>
            {
                using (inner.Emitter.Writer.Scope())
                {
                    switch (body)
                    {
                        case BlockSyntax block:
                            inner.Visitor.Visit(block);
                            break;

                        case ExpressionSyntax expr:
                            inner.Visitor.Visit(expr);
                            inner.Emitter.Writer.AppendLine(";");
                            break;
                    }
                }
            });
    }

}
