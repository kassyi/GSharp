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
        bool isVoidExpression = false)
    {
        context.Emitter.CallableDepth++;
        try
        {
            // The body runs where it is called, not where it is made: the loops around a macro body that made it do not hold
            // its reads of the mask. It is written with a plan of its own: a loop in it is keyed by its own counters
            if (block != null)
            {
                NestedIterationPlan.WriteWithPlan(
                    block,
                    ImmutableArray<IterationKey>.Empty,
                    ref context,
                    block,
                    static (ref TranspileContext inner, BlockSyntax body) => inner.Visitor.VisitStatementOrBlock(body));
            }
            else if (expressionBody != null)
            {
                NestedIterationPlan.WriteWithPlan(
                    expressionBody,
                    ImmutableArray<IterationKey>.Empty,
                    ref context,
                    (expressionBody, isVoidExpression),
                    static (ref TranspileContext inner, (ExpressionSyntax Body, bool IsVoid) state) =>
                    {
                        using (inner.Emitter.Writer.Scope())
                        {
                            // A SharedMemory<T> created inside the expression is declared before the return, as for a method
                            StatementPrelude.Emit(state.Body, ref inner);
                            inner.Emitter.Writer.AppendIf(!state.IsVoid, "return ");
                            inner.Visitor.Visit(state.Body);
                            inner.Emitter.Writer.AppendLine(";");
                        }
                    });
            }
        }
        finally
        {
            context.Emitter.CallableDepth--;
        }
    }
}
