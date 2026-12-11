using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;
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

        WriteWithoutParentheses(expression, in context);

        for (var i = 0; i < expression.Parentheses; i++)
        {
            writer.Append(')');
        }
    }

    /// <summary>
    /// Writes <paramref name="expression"/> without the parentheses the source had around it, where the C++ form
    /// brings its own (the arguments of a call). A conversion that writes no cast of its own is looked through: the
    /// parentheses are those of the expression it converts.
    /// </summary>
    /// <exception cref="InvalidOperationException">The expression is one the writer does not spell.</exception>
    public static void WriteUnwrapped(IrExpression expression, in IrCppContext context) =>
        WriteWithoutParentheses(IrCppOperand.Unconverted(expression), in context);

    private static void WriteWithoutParentheses(IrExpression expression, in IrCppContext context)
    {
        switch (expression)
        {
            case IrConstant constant:
                IrCppLeafWriter.WriteConstant(constant, in context);
                break;
            case IrVariableReference reference:
                IrCppLeafWriter.WriteVariable(reference, in context);
                break;
            case IrUnary unary:
                IrCppUnaryWriter.Write(unary, in context);
                break;
            case IrBinary binary:
                IrCppBinaryWriter.Write(binary, in context);
                break;
            case IrLogical logical:
                IrCppBinaryWriter.Write(logical, in context);
                break;
            case IrConditional conditional:
                IrCppConditionalWriter.Write(conditional, in context);
                break;
            case IrConversion conversion:
                IrCppConversionWriter.Write(conversion, in context);
                break;
            case IrSequence sequence:
                IrCppSequenceWriter.Write(sequence, in context);
                break;
            case IrCall { Classification.Split: { IsSplit: true, Kind: IrSplitKind.BlockBarrier } } barrier
                when context.Environment.Profile.Splits == IrSplitPolicy.BlockBarrierInPlace:
                IrCppBarrierWriter.Write(barrier, in context);
                break;
            default:
                throw new InvalidOperationException(
                    $"The writer does not spell the expression at offset {expression.Source.Start}.");
        }
    }
}
