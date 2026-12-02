using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Hands each IR expression to the writer of its family and writes the parentheses of the source around it; a family
/// adds its case here.
/// </summary>
internal static class IrCppExpressionWriter
{
    /// <summary>Writes <paramref name="expression"/> with as many parentheses around it as the source had.</summary>
    /// <exception cref="InvalidOperationException">The expression is one the writer does not spell.</exception>
    public static void Write(IrExpression expression, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        for (var i = 0; i < expression.Parentheses; i++)
        {
            writer.Append('(');
        }

        switch (expression)
        {
            case IrConstant constant:
                IrCppLeafWriter.WriteConstant(constant, in context);
                break;
            case IrVariableReference reference:
                IrCppLeafWriter.WriteVariable(reference, in context);
                break;
            default:
                throw new InvalidOperationException(
                    $"The writer does not spell the expression at offset {expression.Source.Start}.");
        }

        for (var i = 0; i < expression.Parentheses; i++)
        {
            writer.Append(')');
        }
    }
}
