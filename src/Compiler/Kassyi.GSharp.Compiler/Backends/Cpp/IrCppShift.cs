using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Classifying;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Spells a shift from the decision of the IR: the C++ operator with its count masked as C# defines, and the test of
/// which shifts the C++ operators can stand for.
/// </summary>
internal static class IrCppShift
{
    /// <summary>
    /// Whether the shift <paramref name="binary"/> can be written as the C++ operator <c>&lt;&lt;</c> or
    /// <c>&gt;&gt;</c>:
    /// not a <c>&gt;&gt;&gt;</c> of a signed type, which is a logical shift and not the arithmetic one.
    /// </summary>
    public static bool IsShiftOperator(IrBinary binary) =>
        IsShiftOperator(binary.Operator.Kind, IrNumericFacts.SourceType(binary.Left));

    /// <summary>
    /// Whether a shift of kind <paramref name="kind"/> whose left operand has the type <paramref name="left"/> can be
    /// written as the C++ operator <c>&lt;&lt;</c> or <c>&gt;&gt;</c>: not a <c>&gt;&gt;&gt;</c> of a signed type.
    /// </summary>
    public static bool IsShiftOperator(BinaryOperatorKind kind, ITypeSymbol? left) =>
        kind != BinaryOperatorKind.UnsignedRightShift ||
        left?.SpecialType is
            SpecialType.System_Byte or SpecialType.System_UInt16 or SpecialType.System_UInt32 or
            SpecialType.System_UInt64 or SpecialType.System_UIntPtr or SpecialType.System_Char;

    /// <summary>Writes the shift <paramref name="binary"/> whose count is masked by <paramref name="mask"/>.</summary>
    /// <exception cref="InvalidOperationException">The shift is a <c>&gt;&gt;&gt;</c> of a signed type.</exception>
    public static void Write(IrBinary binary, int mask, in IrCppContext context)
    {
        // <left><<|>><count>: a shift that stays a C++ operator uses the low bits of its count (C# spec section 12.11)
        var writer = context.Environment.Writer;
        IrCppExpressionWriter.Write(binary.Left, in context);
        if (!IsShiftOperator(binary))
        {
            throw new InvalidOperationException("A signed >>> is a logical shift, which no C++ shift operator is.");
        }

        writer.Append(IrCppOperatorText.Of(binary.Operator.Kind == BinaryOperatorKind.LeftShift
            ? BinaryOperatorKind.LeftShift
            : BinaryOperatorKind.RightShift));
        if (binary.Right.ConstantValue is { HasValue: true, Value: int constant })
        {
            if ((constant & mask) == constant)
            {
                IrCppExpressionWriter.Write(binary.Right, in context);
            }
            else
            {
                writer.Append(constant & mask);
            }

            return;
        }

        using (writer.Parentheses())
        {
            WriteCount(binary.Right, in context);
            writer.Append($"&{mask}");
        }
    }

    // The left operand of &: parenthesized when its C++ binds more loosely
    private static void WriteCount(IrExpression count, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        if (!BindsLooserThanBitwiseAnd(IrCppOperand.Unconverted(count)))
        {
            IrCppExpressionWriter.WriteUnwrapped(count, in context);
            return;
        }

        using (writer.Parentheses())
        {
            IrCppExpressionWriter.WriteUnwrapped(count, in context);
        }
    }

    private static bool BindsLooserThanBitwiseAnd(IrExpression expression) => expression is
        IrAssignment or IrCompoundAssignment or IrLogical or IrCoalesce or
        IrBinary { Operator.Kind: BinaryOperatorKind.Or or BinaryOperatorKind.ExclusiveOr };
}
