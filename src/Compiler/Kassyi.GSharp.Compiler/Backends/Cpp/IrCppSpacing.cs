using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Statements;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Keeps an operator that ends in <c>-</c> or <c>+</c> apart from an operand that begins with the same sign, which C++
/// would read as <c>--</c> or <c>++</c> (<c>x - -y</c>, <c>- -x</c>, <c>x + +y</c>). This is the one place where the
/// output has a space that is not part of a declaration.
/// </summary>
internal static class IrCppSpacing
{
    /// <summary>
    /// Writes <paramref name="text"/>, then a space when it ends in <c>-</c> or <c>+</c> and the C++ of
    /// <paramref name="right"/> begins with the same sign; <paramref name="right"/> is <see langword="null"/> where
    /// what follows is known not to begin with a sign (a converted operand begins with a parenthesis).
    /// </summary>
    public static void AppendOperator(SourceWriter writer, string text, IrExpression? right)
    {
        writer.Append(text);
        if (right is not null && text.Length > 0 && text[text.Length - 1] is '-' or '+' &&
            StartsWithSign(right, text[text.Length - 1]))
        {
            writer.Append(' ');
        }
    }

    /// <summary>
    /// Whether the C++ of <paramref name="expression"/> begins with <paramref name="sign"/>: the leftmost operand,
    /// down to a prefix operator. A negated numeric literal or an integer constant is written as its value,
    /// parenthesized when negative, and an operator written as a Prelude call begins with its name, so neither begins
    /// with a sign.
    /// </summary>
    public static bool StartsWithSign(IrExpression expression, char sign) =>
        StartsWithSign(expression, sign, out _);

    /// <summary>
    /// Whether the C++ of <paramref name="expression"/> begins with <paramref name="sign"/> where the walk passes a
    /// sequence (<paramref name="throughSequence"/>). The syntax route looks at the leftmost operand of the source
    /// expression the sequence was made of, which the sequence no longer holds: a parenthesis around the first
    /// operand of a flattened operator is lost, so the answer through a sequence is only a guess when it is
    /// <see langword="true"/>, and the support row declines the operator in that case.
    /// </summary>
    public static bool StartsWithSign(IrExpression expression, char sign, out bool throughSequence)
    {
        throughSequence = false;
        while (true)
        {
            if (expression.Parentheses > 0 || IsWrittenAsCallOrConstant(expression))
            {
                return false;
            }

            switch (expression)
            {
                case IrSequence sequence:
                    // The value is the operator over the temporaries; the leftmost operand is the first temporary
                    throughSequence = true;
                    if (IsWrittenAsCallOrConstant(sequence.Value) || sequence.SideEffects.Length == 0 ||
                        sequence.SideEffects[0] is not IrLocalDeclaration { Initializer: { } first })
                    {
                        return false;
                    }

                    expression = first;
                    break;
                case IrConversion { IsImplicit: true } conversion
                    when conversion.Decided.Form == IrConversionForm.Transparent:
                    expression = conversion.Operand;
                    break;
                case IrUnary unary:
                    return !IsNegatedNumericLiteral(unary) && IrCppOperatorText.Of(unary.Operator.Kind)[0] == sign;
                case IrBinary binary:
                    expression = binary.Left;
                    break;
                case IrLogical logical:
                    expression = logical.Left;
                    break;
                case IrConditional conditional:
                    expression = conditional.Condition;
                    break;
                case IrFieldReference { Receiver: { } receiver }:
                    expression = receiver;
                    break;
                case IrElementReference element:
                    expression = element.Receiver;
                    break;
                case IrPropertyReference { Receiver: { } receiver }:
                    expression = receiver;
                    break;
                default:
                    return false;
            }
        }
    }

    /// <summary><c>-</c> applied to a numeric literal (<c>-5</c>, <c>-2147483648</c>).</summary>
    public static bool IsNegatedNumericLiteral(IrUnary unary) =>
        unary.Operator.Kind == UnaryOperatorKind.Minus &&
        unary.Operand is IrConstant { Parentheses: 0, LiteralText: not null };

    // An operator that the decision writes as its value or as a call of a Prelude function
    private static bool IsWrittenAsCallOrConstant(IrExpression expression) => expression switch
    {
        IrBinary binary => IrCppBinaryShapes.Of(binary) is
            IrCppBinaryShape.Folded or IrCppBinaryShape.FoldedBool or IrCppBinaryShape.Helper,
        IrUnary unary => unary.Decided.Folded is not null || unary.Decided.Helper is not null,
        IrConversion { IsImplicit: false } conversion => conversion.Decided.Form == IrConversionForm.Folded,
        _ => false
    };
}
