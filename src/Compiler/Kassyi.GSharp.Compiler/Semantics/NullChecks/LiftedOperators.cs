using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>What a lifted operator does with one operand (C# spec §12.4.8).</summary>
internal enum LiftedOperandKind
{
    /// <summary>A value of a <c>Nullable&lt;T&gt;</c> type: the operator tests <c>HasValue</c> and reads <c>Value</c>.</summary>
    Nullable,

    /// <summary>A value that is converted to <c>Nullable&lt;T&gt;</c> by the lifting only: never null.</summary>
    NonNull,

    /// <summary>The constant <see langword="null"/> (a null literal or <see langword="default"/>): always null.</summary>
    NullConstant
}

/// <summary>One operand of a lifted operator.</summary>
/// <param name="Kind">What the operator does with it.</param>
/// <param name="Syntax">The expression that gives its value; null for a null constant.</param>
/// <param name="Type">
/// The type the operator takes it as: <c>T?</c> for a <see cref="LiftedOperandKind.Nullable"/> operand, <c>T</c> for a
/// <see cref="LiftedOperandKind.NonNull"/> one (the operand after its implicit conversion, <c>short?</c> to
/// <c>int?</c> included).
/// </param>
internal readonly record struct LiftedOperand(LiftedOperandKind Kind, ExpressionSyntax? Syntax, ITypeSymbol Type);

/// <summary>The shape of the result of a lifted binary operator.</summary>
internal enum LiftedBinaryForm
{
    /// <summary>Arithmetic, bitwise and shift operators: <c>null</c> when an operand is, else the operation on the values.</summary>
    Arithmetic,

    /// <summary><c>==</c> and <c>!=</c> (null equals null) and <c>&lt; &gt; &lt;= &gt;=</c> (false when an operand is null): a <c>bool</c>.</summary>
    Comparison,

    /// <summary><c>&amp;</c> and <c>|</c> of <c>bool?</c>: three-valued logic.</summary>
    BooleanLogic
}

/// <summary>The decision of how a lifted binary operator is written; no text.</summary>
/// <param name="Form">The shape of the result.</param>
/// <param name="Kind">The operator.</param>
/// <param name="Left">The left operand.</param>
/// <param name="Right">The right operand.</param>
/// <param name="ResultType">The type of the operation (<c>R?</c>, or <c>bool</c> for a comparison).</param>
internal readonly record struct LiftedBinaryPlan(
    LiftedBinaryForm Form,
    BinaryOperatorKind Kind,
    LiftedOperand Left,
    LiftedOperand Right,
    ITypeSymbol ResultType)
{
    /// <summary>The type of the result without the <c>Nullable</c>.</summary>
    public ITypeSymbol ResultValueType => ResultType.UnwrapNullable();
}

/// <summary>
/// Plans the lifted operators of a <c>Nullable&lt;T&gt;</c>: Roslyn lowers them to a test of <c>HasValue</c> and the
/// operator on the values (<c>LocalRewriter_BinaryOperator</c>), which is what the plan describes.
/// </summary>
internal static class LiftedOperators
{
    /// <summary>
    /// The plan of the lifted predefined binary operator <paramref name="operation"/>; null for any other operation,
    /// and for a user-defined operator (which is a macro or an error, never lifted here).
    /// </summary>
    public static LiftedBinaryPlan? PlanBinary(IBinaryOperation operation)
    {
        if (!operation.IsLifted || operation.OperatorMethod != null || operation.Type is not { } resultType ||
            ClassifyOperand(operation.LeftOperand) is not { } left ||
            ClassifyOperand(operation.RightOperand) is not { } right)
        {
            return null;
        }

        var kind = operation.OperatorKind;
        var form = kind switch
        {
            BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or BinaryOperatorKind.LessThan or
                BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThan or
                BinaryOperatorKind.GreaterThanOrEqual => LiftedBinaryForm.Comparison,
            BinaryOperatorKind.And or BinaryOperatorKind.Or when
                resultType.UnwrapNullable().SpecialType == SpecialType.System_Boolean => LiftedBinaryForm.BooleanLogic,
            _ => LiftedBinaryForm.Arithmetic
        };
        return new LiftedBinaryPlan(form, kind, left, right, resultType);
    }

    /// <summary>
    /// How the operator takes <paramref name="operand"/>, as the operation shows it (the operand after the implicit
    /// conversion that lifts it); null when it has no expression to write.
    /// </summary>
    public static LiftedOperand? ClassifyOperand(IOperation operand)
    {
        if (operand.Type is not { } type)
        {
            return null;
        }

        if (IsNullConstant(operand))
        {
            return new LiftedOperand(LiftedOperandKind.NullConstant, null, type);
        }

        if (!IsNullable(type))
        {
            return operand.Syntax is ExpressionSyntax plain
                ? new LiftedOperand(LiftedOperandKind.NonNull, plain, type)
                : null;
        }

        // The implicit conversion of a value to T?: the value is never null (a lifted conversion, short? to int?, has a
        // Nullable operand and stays one). The value is declared as T, which C++ converts as C# does for an implicit
        // numeric conversion. A cast ((int?)d) is written as it is, since its conversion (saturating double to int) is
        // not C++'s; a user-defined conversion is not lifted here
        if (operand is IConversionOperation
            {
                Operand: { Type: { } source, Syntax: ExpressionSyntax inner }
            } conversion &&
            !IsNullable(source))
        {
            if (conversion.OperatorMethod is not null)
            {
                return null;
            }

            if (conversion.IsImplicit)
            {
                return new LiftedOperand(LiftedOperandKind.NonNull, inner, type.UnwrapNullable());
            }
        }

        return operand.Syntax is ExpressionSyntax syntax
            ? new LiftedOperand(LiftedOperandKind.Nullable, syntax, type)
            : null;
    }

    private static bool IsNullable(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    // The null literal, default, and a conversion of one of them to a Nullable type
    private static bool IsNullConstant(IOperation operation) =>
        operation switch
        {
            { ConstantValue: { HasValue: true, Value: null } } => true,
            IDefaultValueOperation { Type: { } type } => IsNullable(type),
            IConversionOperation conversion => IsNullConstant(conversion.Operand),
            _ => false
        };
}
