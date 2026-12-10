namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Provides shared logic for transpiling C# anonymous functions and local functions into C++ capture-by-reference lambdas.
/// </summary>
internal static class LambdaTranspilerHelper
{
    /// <summary>Writes the body of a lambda, a local function or a member of a struct that the kernel's code reaches.</summary>
    /// <param name="context">The context whose writer receives the body.</param>
    /// <param name="block">The block body, or null for an expression body.</param>
    /// <param name="expressionBody">The expression body, or null for a block body.</param>
    /// <param name="isVoidExpression">Whether the expression body has no value to return.</param>
    /// <param name="keepsDefinitionGuards">
    /// Whether a failed check in the body also disposes the guards of the <c>using</c> scopes around the definition
    /// (<see cref="LambdaCallSites"/>). The body of a struct member never does: it is a function of its own.
    /// </param>
    public static void TranspileLambdaBody(
        ref TranspileContext context,
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        bool isVoidExpression = false,
        bool keepsDefinitionGuards = false)
    {
        context.Emitter.CallableDepth++;
        var previousGuardBase = context.Emitter.GuardBase;
        if (!keepsDefinitionGuards)
        {
            context.Emitter.GuardBase = context.Emitter.ActiveGuards.Count;
        }

        try
        {
            if (block != null)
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
            context.Emitter.GuardBase = previousGuardBase;
        }
    }
}
