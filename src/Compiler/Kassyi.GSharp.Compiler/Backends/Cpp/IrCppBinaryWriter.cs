using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Classifying;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Spells a binary operator from the decision of the IR: its value, a Prelude call with the place of its check, a
/// masked shift, or the C++ operator with the operands converted to the type C# gives the operation.
/// </summary>
internal static class IrCppBinaryWriter
{
    /// <summary>Writes <paramref name="binary"/>, without the parentheses of the source around it.</summary>
    /// <exception cref="InvalidOperationException">The operator has no C++ spelling.</exception>
    public static void Write(IrBinary binary, in IrCppContext context)
    {
        if (binary.Operator.Method is not null)
        {
            throw new InvalidOperationException("A user-defined operator has no C++ operator to spell.");
        }

        var writer = context.Environment.Writer;
        var decided = binary.Decided;
        if (decided.Folded is { } folded)
        {
            writer.Append(ConstexprLiteral.FormatCppConstant(folded.Type, folded.Value));
        }
        else if (IsStringComparisonFoldedToBool(binary, out var truth))
        {
            writer.Append(ConstexprLiteral.FormatCppConstant(binary.Type, truth));
        }
        else if (IsFloatingDivisionByConstantZero(binary))
        {
            throw new InvalidOperationException(
                "A division by a constant zero is written as the value C# folds it to.");
        }
        else if (decided.FloatingRemainder is { } remainder)
        {
            WriteRemainder(binary, remainder, in context);
        }
        else if (decided.Helper is { } helper)
        {
            WriteHelperCall(binary, helper, in context);
        }
        else if (decided.ShiftMask != 0)
        {
            WriteShift(binary, decided.ShiftMask, in context);
        }
        else
        {
            WriteOperator(binary, in context);
        }
    }

    /// <summary>Writes <paramref name="logical"/>, without the parentheses of the source around it.</summary>
    public static void Write(IrLogical logical, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        IrCppExpressionWriter.Write(logical.Left, in context);
        IrCppSpacing.AppendOperator(writer, logical.IsAnd ? "&&" : "||", logical.Right);
        IrCppExpressionWriter.Write(logical.Right, in context);
    }

    /// <summary>
    /// Whether <paramref name="binary"/> is a division of a floating-point constant by a constant zero, which C#
    /// folds to an infinity or NaN and the syntax route writes as that value in the type of its use.
    /// </summary>
    public static bool IsFloatingDivisionByConstantZero(IrBinary binary) =>
        binary is
        {
            Operator.Kind: BinaryOperatorKind.Divide,
            ConstantValue.HasValue: true,
            Type.SpecialType: SpecialType.System_Single or SpecialType.System_Double,
            Right.ConstantValue: { HasValue: true, Value: { } divisor }
        } && Convert.ToDouble(divisor, CultureInfo.InvariantCulture) == 0;

    /// <summary>
    /// Whether <paramref name="binary"/> compares two strings that are constants: the <see langword="bool"/> C# folds
    /// it to is written, since a string has no device form.
    /// </summary>
    public static bool IsStringComparisonFoldedToBool(IrBinary binary, out bool truth)
    {
        truth = binary.ConstantValue is { HasValue: true, Value: bool value } && value;
        return binary.ConstantValue is { HasValue: true, Value: bool } && GpuCodeConstraints.IsString(binary.Left.Type);
    }

    // The place of the check first, as the syntax route plans it when it enters the node, then the operands
    private static void WriteHelperCall(IrBinary binary, string helper, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        NullCheckSite? site = binary.Decided.Site is { } errorSite ? context.Outputs.PlanSite(errorSite) : null;
        writer.Append(helper);
        using (writer.Parentheses())
        {
            IrCppExpressionWriter.WriteUnwrapped(binary.Left, in context);
            writer.Append(',');
            IrCppExpressionWriter.WriteUnwrapped(binary.Right, in context);
            NullCheckSiteWriter.AppendSiteArgument(writer, site);
        }
    }

    // fmodf(<left>,<right>) with each operand converted to the type of the operation: the remainder is not a promoting
    // operator, so whether an operand is converted is not in the decision
    private static void WriteRemainder(IrBinary binary, string remainder, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        var type = binary.Type;
        writer.Append(remainder);
        using (writer.Parentheses())
        {
            IrCppOperand.WriteUnwrapped(binary.Left, ConvertsTo(binary.Left, type), type, in context);
            writer.Append(',');
            IrCppOperand.WriteUnwrapped(binary.Right, ConvertsTo(binary.Right, type), type, in context);
        }
    }

    private static bool ConvertsTo(IrExpression operand, ITypeSymbol type) =>
        ArithmeticConversions.IsConverted(IrNumericFacts.SourceType(operand), type);

    /// <summary>
    /// Whether the shift <paramref name="binary"/> can be written as the C++ operator <c>&lt;&lt;</c> or
    /// <c>&gt;&gt;</c>:
    /// not a <c>&gt;&gt;&gt;</c> of a signed type, which is a logical shift and not the arithmetic one.
    /// </summary>
    public static bool IsShiftOperator(IrBinary binary) =>
        binary.Operator.Kind != BinaryOperatorKind.UnsignedRightShift ||
        IrNumericFacts.SourceType(binary.Left)?.SpecialType is
            SpecialType.System_Byte or SpecialType.System_UInt16 or SpecialType.System_UInt32 or
            SpecialType.System_UInt64 or SpecialType.System_UIntPtr or SpecialType.System_Char;

    // <left><<|>><count>: a shift that stays a C++ operator uses the low bits of its count (C# spec section 12.11)
    private static void WriteShift(IrBinary binary, int mask, in IrCppContext context)
    {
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
            WriteShiftCount(binary.Right, in context);
            writer.Append($"&{mask}");
        }
    }

    // The left operand of &: parenthesized when its C++ binds more loosely
    private static void WriteShiftCount(IrExpression count, in IrCppContext context)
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

    // <left><op><right>, in the form the decision gives: cast back to a narrow enum, operands converted, or plain
    private static void WriteOperator(IrBinary binary, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        var decided = binary.Decided;
        if (binary.Operator.Kind == BinaryOperatorKind.UnsignedRightShift)
        {
            throw new InvalidOperationException("C++ has no >>>; only a shift with a masked count is written as >>.");
        }

        var text = IrCppOperatorText.Of(binary.Operator.Kind);
        if (decided.NarrowEnumType is { } narrowEnumType)
        {
            using (writer.Parentheses())
            {
                context.Environment.AppendType(narrowEnumType);
            }

            using (writer.Parentheses())
            {
                WritePlain(binary, text, in context);
            }

            return;
        }

        if (decided.PromotedType is { } promotedType)
        {
            // A converted operand begins with a parenthesis: the operator needs no space before it
            IrCppOperand.Write(binary.Left, decided.ConvertsLeft, promotedType, in context);
            IrCppSpacing.AppendOperator(writer, text, decided.ConvertsRight ? null : binary.Right);
            IrCppOperand.Write(binary.Right, decided.ConvertsRight, promotedType, in context);
            return;
        }

        WritePlain(binary, text, in context);
    }

    private static void WritePlain(IrBinary binary, string text, in IrCppContext context)
    {
        IrCppExpressionWriter.Write(binary.Left, in context);
        IrCppSpacing.AppendOperator(context.Environment.Writer, text, binary.Right);
        IrCppExpressionWriter.Write(binary.Right, in context);
    }
}
