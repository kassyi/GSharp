using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Backends.Cpp.Support;

/// <summary>
/// The rows of the C++ writer for the operators, the conditional and the conversions: a form is spelled when the
/// decision of the node holds all that the C++ needs, and not when the syntax route reports a diagnostic or decides
/// by the position of the syntax.
/// </summary>
internal static class IrCppSupportOperators
{
    private const string Location = "Location";
    private const string NoOperator = "NoOperator";

    // An operator that ends in a sign, over a sequence whose first operand begins with that sign: the syntax route
    // puts a space between them by the leftmost operand of the source, which the sequence no longer holds exactly
    private const string SignedSequence = "SignedSequence";

    /// <summary>
    /// Whether <paramref name="node"/> is an operator, a conditional or a conversion and, when it is, whether the C++
    /// writer spells it on <paramref name="profile"/>; the operands are counted on their own.
    /// </summary>
    public static bool TryOf(IrNode node, IrNode? parent, CppBodyProfile profile, out IrSupport support)
    {
        IrSupport? row = node switch
        {
            IrUnary unary => OfUnary(unary),
            IrBinary binary => OfBinary(binary),
            IrLogical logical => logical.Category == IrCategory.Location
                ? IrSupport.Unspelled(Location)
                : IrSupport.Spelled("Logical"),
            IrConditional conditional => OfConditional(conditional),
            IrConversion conversion => OfConversion(conversion, profile),
            _ => null
        };
        support = row.GetValueOrDefault();
        return row.HasValue;
    }

    private static IrSupport OfUnary(IrUnary unary)
    {
        if (unary.Operator.Method is not null)
        {
            return IrSupport.Unspelled("UserDefined");
        }

        if (unary.Category == IrCategory.Location)
        {
            return IrSupport.Unspelled(Location);
        }

        // The index from the end (^1) and the like: C++ has no operator for them
        if (!IrCppOperatorText.TryOf(unary.Operator.Kind, out _))
        {
            return IrSupport.Unspelled(NoOperator);
        }

        var decided = unary.Decided;
        if (decided.Folded is null && decided.Helper is null && !decided.ConvertsOperand &&
            IrCppOperatorText.Of(unary.Operator.Kind) is [.., ('-' or '+') and var sign] &&
            IrCppSpacing.StartsWithSign(unary.Operand, sign, out var throughSequence) && throughSequence)
        {
            return IrSupport.Unspelled(SignedSequence);
        }

        return IrSupport.Spelled(
            decided.Folded is not null ? IrSupport.FoldedShape
            : decided.Helper is not null ? "Helper"
            : decided.NarrowEnumType is not null ? "NarrowEnum"
            : decided.PromotedType is not null ? "Promoted"
            : "Plain");
    }

    private static IrSupport OfBinary(IrBinary binary)
    {
        if (binary.Operator.Method is not null)
        {
            return IrSupport.Unspelled("UserDefined");
        }

        if (binary.Category == IrCategory.Location)
        {
            return IrSupport.Unspelled(Location);
        }

        // The shape the writer spells; the rows below add only what the writer cannot spell in that shape
        var shape = IrCppBinaryShapes.Of(binary);
        if (shape == IrCppBinaryShape.Folded)
        {
            return IrSupport.Spelled(IrSupport.FoldedShape);
        }

        // The syntax route writes the operands of a delegate operator as they are; a delegate has no C++ operator
        if (binary.Left.Type.TypeKind == TypeKind.Delegate || binary.Right.Type.TypeKind == TypeKind.Delegate)
        {
            return IrSupport.Unspelled("Delegate");
        }

        var kind = binary.Operator.Kind;
        if (shape is IrCppBinaryShape.Plain or IrCppBinaryShape.NarrowEnum or IrCppBinaryShape.Promoted &&
            !(shape == IrCppBinaryShape.Promoted && binary.Decided.ConvertsRight) &&
            IrCppOperatorText.TryOf(kind, out var text) && text is [.., ('-' or '+') and var sign] &&
            IrCppSpacing.StartsWithSign(binary.Right, sign, out var throughSequence) && throughSequence)
        {
            return IrSupport.Unspelled(SignedSequence);
        }

        return shape switch
        {
            IrCppBinaryShape.FoldedBool => IrSupport.Spelled(IrSupport.FoldedBoolShape),
            IrCppBinaryShape.Remainder => IrSupport.Spelled("FloatingRemainder"),
            IrCppBinaryShape.Helper => IrSupport.Spelled("Helper"),
            // The decision holds the type of a folded integer only: where C# folds a floating-point division by zero,
            // the value would be written in the type of the place that uses it, which the decision does not hold
            IrCppBinaryShape.Unsupported => IrSupport.Unspelled("FloatDivisionByZero"),
            _ when !IrCppOperatorText.TryOf(kind, out _) && kind != BinaryOperatorKind.UnsignedRightShift =>
                IrSupport.Unspelled(NoOperator),
            // A >>> of a signed type is not the C++ operator >>, whatever the decision says about its count
            IrCppBinaryShape.Shift => IrCppShift.IsShiftOperator(binary)
                ? IrSupport.Spelled("Shift")
                : IrSupport.Unspelled("UnsignedShift"),
            _ when kind == BinaryOperatorKind.UnsignedRightShift => IrSupport.Unspelled("UnsignedShift"),
            IrCppBinaryShape.NarrowEnum => IrSupport.Spelled("NarrowEnum"),
            IrCppBinaryShape.Promoted => IrSupport.Spelled("Promoted"),
            _ => IrSupport.Spelled("Plain")
        };
    }

    private static IrSupport OfConditional(IrConditional conditional)
    {
        if (conditional.IsRef)
        {
            return IrSupport.Unspelled("RefConditional");
        }

        // The syntax route converts a branch that is null or of another type to the nullable type, and spells the
        // branch of an array or a span as a view; the decision holds neither
        if (conditional.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
        {
            return IrSupport.Unspelled("NullableConditional");
        }

        if (conditional.Type.IsArrayLikeType())
        {
            return IrSupport.Unspelled("ArrayConditional");
        }

        return IrSupport.Spelled(conditional.Decided.PromotedType is null ? "Plain" : "Promoted");
    }

    private static IrSupport OfConversion(IrConversion conversion, CppBodyProfile profile)
    {
        var decided = conversion.Decided;
        // Only the forms IrCppConversionWriter spells: a form added to the decision is not spelled until it is listed
        if (decided.Form is not (IrConversionForm.Transparent or IrConversionForm.Folded or
            IrConversionForm.FloatToInteger or IrConversionForm.Cast))
        {
            return IrSupport.Unspelled(decided.Form.ToString());
        }

        if (conversion.Category == IrCategory.Location)
        {
            return IrSupport.Unspelled(Location);
        }

        var typeShape = IrCppSupportTypes.UnspellableShape(conversion.Type, profile) ??
                        IrCppSupportTypes.UnspellableShape(conversion.Operand.Type, profile);
        if (typeShape is not null)
        {
            return IrCppSupportTypes.Unspelled(typeShape);
        }

        // The syntax route writes the cast of null to an array or a span as an empty view of its own
        if (decided.Form == IrConversionForm.Cast && conversion.Type.IsArrayLikeType() &&
            IrCppOperand.Unconverted(conversion.Operand) is IrConstant { Value: null })
        {
            return IrSupport.Unspelled("NullArrayCast");
        }

        return IrSupport.Spelled(decided.Form.ToString());
    }
}
