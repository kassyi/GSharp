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
    /// <param name="isFunctionOfItsOwn">
    /// Whether the body is a function of its own (a member of a struct): a failed check in it disposes no guard of the
    /// <c>using</c> scopes that happen to be open where the compiler writes it. A lambda or a local function keeps the
    /// guards around its definition: they are in scope wherever it is called, and C# disposes at least these when the
    /// failure leaves it (the guards of a deeper call site are not known to it).
    /// </param>
    public static void TranspileLambdaBody(
        ref TranspileContext context,
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        bool isVoidExpression = false,
        bool isFunctionOfItsOwn = false)
    {
        context.Emitter.CallableDepth++;
        var previousGuardBase = context.Emitter.GuardBase;
        if (isFunctionOfItsOwn)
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
