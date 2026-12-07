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
            if (block != null && NestedIterationPlan.TryPlan(block, ref context, out var nested))
            {
                EmitWithPlan(ref context, block, nested);
            }
            else if (block != null)
            {
                context.Visitor.VisitStatementOrBlock(block);
            }
            else if (expressionBody != null)
            {
                using (context.Emitter.Writer.Scope())
                {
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

    // The body is written with its own plan: a loop in it is keyed by its own counters, and the counters are declared in a
    // block around it. The plan and the counter numbering of the method come back when the body ends.
    private static void EmitWithPlan(ref TranspileContext context, BlockSyntax block, ActiveMaskIterationPlan nested)
    {
        var previousIterations = context.Emitter.ActiveMaskIterations;
        var previousNextCounter = context.Emitter.NextIterationCounter;
        context.Emitter.ActiveMaskIterations = nested;
        if (nested.CounterCount > 0)
        {
            context.Emitter.NextIterationCounter = nested.FirstCounter + nested.CounterCount;
        }

        try
        {
            if (nested.CounterCount > 0)
            {
                using (context.Emitter.Writer.Scope())
                {
                    ActiveMaskIterationEmitter.EmitDeclarations(nested, ref context);
                    context.Visitor.VisitStatementOrBlock(block);
                }
            }
            else
            {
                context.Visitor.VisitStatementOrBlock(block);
            }
        }
        finally
        {
            context.Emitter.ActiveMaskIterations = previousIterations;
            context.Emitter.NextIterationCounter = previousNextCounter;
        }
    }
}
