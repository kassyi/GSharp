using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>How the C++ writer spells a binary operator whose decision is made.</summary>
internal enum IrCppBinaryShape
{
    /// <summary>The value C# folds the operation to.</summary>
    Folded,

    /// <summary>The <see langword="bool"/> C# folds a comparison of two constant strings to.</summary>
    FoldedBool,

    /// <summary>A division of a floating-point constant by a constant zero: no shape the decision holds.</summary>
    Unsupported,

    /// <summary>A call of the floating-point remainder function.</summary>
    Remainder,

    /// <summary>A call of a Prelude helper, with the place of its check.</summary>
    Helper,

    /// <summary>A shift whose count is masked.</summary>
    Shift,

    /// <summary>The operator cast back to a narrow enum.</summary>
    NarrowEnum,

    /// <summary>The operator with its operands converted to the promoted type.</summary>
    Promoted,

    /// <summary>The C++ operator between the operands as they are.</summary>
    Plain
}

/// <summary>The one classification of a decided binary operator that every C++ writer and table row reads.</summary>
internal static class IrCppBinaryShapes
{
    /// <summary>
    /// The shape of <paramref name="binary"/>, in the order the writer tests: its value, a division by a constant
    /// zero, the remainder, a helper, a shift, a narrow enum, a promoted operand, the plain operator.
    /// </summary>
    public static IrCppBinaryShape Of(IrBinary binary)
    {
        var decided = binary.Decided;
        if (decided.Folded is not null)
        {
            return IrCppBinaryShape.Folded;
        }

        if (IrCppBinaryWriter.IsStringComparisonFoldedToBool(binary, out _))
        {
            return IrCppBinaryShape.FoldedBool;
        }

        if (IrCppBinaryWriter.IsFloatingDivisionByConstantZero(binary))
        {
            return IrCppBinaryShape.Unsupported;
        }

        if (decided.FloatingRemainder is not null)
        {
            return IrCppBinaryShape.Remainder;
        }

        if (decided.Helper is not null)
        {
            return IrCppBinaryShape.Helper;
        }

        if (decided.ShiftMask != 0)
        {
            return IrCppBinaryShape.Shift;
        }

        if (decided.NarrowEnumType is not null)
        {
            return IrCppBinaryShape.NarrowEnum;
        }

        return decided.PromotedType is not null ? IrCppBinaryShape.Promoted : IrCppBinaryShape.Plain;
    }
}
