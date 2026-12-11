namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Provides shared logic for transpiling C# anonymous functions and local functions into C++ capture-by-reference lambdas.
/// </summary>
internal static class LambdaTranspilerHelper
{
    public static void TranspileLambdaBody(
        ref TranspileContext context,
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        bool isVoidExpression = false,
        RecursionStackCheck.Entry? stackCheck = null)
    {
        context.Emitter.CallableDepth++;
        try
        {
            if (block != null)
            {
                if (stackCheck is { } check && RecursionStackCheck.Needs(check, ref context))
                {
                    using (context.Emitter.Writer.Scope())
                    {
                        RecursionStackCheck.TryWrite(check, ref context);
                        ActiveMaskIterationEmitter.VisitCallableBody(block, ref context);
                    }
                }
                else
                {
                    ActiveMaskIterationEmitter.VisitCallableBody(block, ref context);
                }
            }
            else if (expressionBody != null)
            {
                using (context.Emitter.Writer.Scope())
                {
                    if (stackCheck is { } check)
                    {
                        RecursionStackCheck.TryWrite(check, ref context);
                    }

                    // A SharedMemory<T> created inside the expression is declared before the return, as for a method
                    StatementPrelude.Emit(expressionBody, ref context);
                    context.Emitter.Writer.AppendIf(!isVoidExpression, "return ");
                    context.Visitor.Visit(expressionBody);
                    context.Emitter.Writer.AppendLine(";");
                }
            }
        }
        finally
        {
            context.Emitter.CallableDepth--;
        }
    }
}
