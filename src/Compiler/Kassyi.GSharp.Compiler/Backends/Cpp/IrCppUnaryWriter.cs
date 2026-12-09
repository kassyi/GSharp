using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>Spells a unary operator from the decision of the IR: its value, a Prelude call or the operator.</summary>
internal static class IrCppUnaryWriter
{
    /// <summary>Writes <paramref name="unary"/>, without the parentheses of the source around it.</summary>
    /// <exception cref="InvalidOperationException">The operator has no C++ spelling.</exception>
    public static void Write(IrUnary unary, in IrCppContext context)
    {
        if (unary.Operator.Method is not null)
        {
            throw new InvalidOperationException("A user-defined operator has no C++ operator to spell.");
        }

        var environment = context.Environment;
        var writer = environment.Writer;
        var decided = unary.Decided;
        if (decided.Folded is { } folded)
        {
            writer.Append(ConstexprLiteral.FormatCppConstant(folded.Type, folded.Value));
            return;
        }

        if (decided.Helper is { } helper)
        {
            writer.Append(helper);
            using (writer.Parentheses())
            {
                IrCppExpressionWriter.WriteUnwrapped(unary.Operand, in context);
            }

            return;
        }

        var text = IrCppOperatorText.Of(unary.Operator.Kind);
        if (decided.NarrowEnumType is { } narrowEnumType)
        {
            WriteNarrowEnum(unary, text, narrowEnumType, in context);
            return;
        }

        if (decided.PromotedType is { } promotedType)
        {
            // A converted operand begins with a parenthesis or is a literal, so it cannot merge with the operator
            IrCppSpacing.AppendOperator(writer, text, decided.ConvertsOperand ? null : unary.Operand);
            IrCppOperand.Write(unary.Operand, decided.ConvertsOperand, promotedType, in context);
            return;
        }

        IrCppSpacing.AppendOperator(writer, text, unary.Operand);
        IrCppExpressionWriter.Write(unary.Operand, in context);
    }

    // (<type>)(<operator><operand>): the result of the operator on a narrow enum is cast back to its type
    private static void WriteNarrowEnum(IrUnary unary, string text, ITypeSymbol narrowEnumType,
        in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        using (writer.Parentheses())
        {
            context.Environment.AppendType(narrowEnumType);
        }

        using (writer.Parentheses())
        {
            IrCppSpacing.AppendOperator(writer, text, unary.Operand);
            IrCppExpressionWriter.Write(unary.Operand, in context);
        }
    }
}
