using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Writes an operand that the decision of its operator converts to the type C# gives the operation, where C++ would
/// convert it to another one.
/// </summary>
internal static class IrCppOperand
{
    /// <summary>
    /// Writes <paramref name="operand"/> converted to <paramref name="type"/> when <paramref name="converts"/>: a
    /// constant as the converted value (<c>(-8LL)</c>), anything else as <c>(&lt;type&gt;)&lt;operand&gt;</c>, with the
    /// operand parenthesized when the cast would bind tighter than it; as it is when it needs no conversion or is a
    /// temporary that already holds the converted value.
    /// </summary>
    /// <exception cref="InvalidOperationException">The operand is one the writer does not spell.</exception>
    public static void Write(IrExpression operand, bool converts, ITypeSymbol type, in IrCppContext context) =>
        Write(operand, converts, type, unwrapped: false, in context);

    /// <summary>
    /// <see cref="Write(IrExpression, bool, ITypeSymbol, in IrCppContext)"/> without the parentheses the source had
    /// around <paramref name="operand"/>, for the arguments of a call.
    /// </summary>
    public static void WriteUnwrapped(IrExpression operand, bool converts, ITypeSymbol type, in IrCppContext context) =>
        Write(operand, converts, type, unwrapped: true, in context);

    /// <summary>
    /// <paramref name="expression"/> without the implicit conversions that write no cast of their own: the expression
    /// the source wrote where C# put the conversion.
    /// </summary>
    public static IrExpression Unconverted(IrExpression expression)
    {
        while (expression is IrConversion { IsImplicit: true } conversion &&
               conversion.Decided.Form == IrConversionForm.Transparent)
        {
            expression = conversion.Operand;
        }

        return expression;
    }

    private static void Write(IrExpression operand, bool converts, ITypeSymbol type, bool unwrapped,
        in IrCppContext context)
    {
        if (!converts || HoldsConvertedValue(operand))
        {
            WriteAs(operand, unwrapped, in context);
            return;
        }

        var writer = context.Environment.Writer;
        if (operand.ConstantValue is { HasValue: true, Value: { } value })
        {
            writer.Append(ConstexprLiteral.FormatCppConstant(type, value));
            return;
        }

        using (writer.Parentheses())
        {
            context.Environment.AppendType(type);
        }

        var written = Unconverted(operand);
        if (BindsTighterThanCast(written, unwrapped))
        {
            WriteAs(operand, unwrapped, in context);
            return;
        }

        using (writer.Parentheses())
        {
            WriteAs(operand, unwrapped: true, in context);
        }
    }

    private static void WriteAs(IrExpression operand, bool unwrapped, in IrCppContext context)
    {
        if (unwrapped)
        {
            IrCppExpressionWriter.WriteUnwrapped(operand, in context);
        }
        else
        {
            IrCppExpressionWriter.Write(operand, in context);
        }
    }

    // A temporary of a declared type holds the value already converted to it
    private static bool HoldsConvertedValue(IrExpression operand) =>
        Unconverted(operand) is IrVariableReference
        {
            Variable: { Kind: IrVariableKind.Temporary, DeclaredTypeForm: IrDeclaredTypeForm.Named }
        };

    // A form whose C++ a cast in front applies to as a whole: a primary or postfix expression, a prefix operator, a
    // cast, or anything in parentheses of its own
    private static bool BindsTighterThanCast(IrExpression expression, bool unwrapped) =>
        (!unwrapped && expression.Parentheses > 0) || expression is
            IrVariableReference or IrConstant or IrFieldReference or IrElementReference or IrPropertyReference or
            IrCall or IrUnary or IrIncrement or IrAddressOf or IrConversion { IsImplicit: false };
}
