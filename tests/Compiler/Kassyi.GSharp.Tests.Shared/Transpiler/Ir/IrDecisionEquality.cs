#nullable enable
using Kassyi.GSharp.Compiler.Ir.Decisions;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Whether two decisions of the same kind of node decide alike, field by field, for the decisions two dialects make
/// of one body. The managed routing, which no dialect changes, is left out.
/// </summary>
internal static class IrDecisionEquality
{
    /// <summary>Whether <paramref name="left"/> and <paramref name="right"/> are the same decision.</summary>
    /// <exception cref="InvalidOperationException">The decision is of a kind this comparison does not know.</exception>
    public static bool Same(IrDecision? left, IrDecision? right) => (left, right) switch
    {
        (null, null) => true,
        (null, _) or (_, null) => false,
        (IrCallDecision a, IrCallDecision b) => SameCall(a, b),
        (IrMemberDecision a, IrMemberDecision b) => a.Form == b.Form && a.ReceiverSite == b.ReceiverSite &&
            a.StackArrayLength == b.StackArrayLength && SameType(a.CopyType, b.CopyType),
        (IrAssignmentDecision a, IrAssignmentDecision b) => a.Store == b.Store && a.Accessor == b.Accessor,
        (IrBinaryDecision a, IrBinaryDecision b) => a.Folded == b.Folded && a.FloatingRemainder == b.FloatingRemainder &&
            a.Helper == b.Helper && a.Site == b.Site && a.ShiftMask == b.ShiftMask &&
            SameType(a.NarrowEnumType, b.NarrowEnumType) && SameType(a.PromotedType, b.PromotedType) &&
            a.ConvertsLeft == b.ConvertsLeft && a.ConvertsRight == b.ConvertsRight,
        (IrUnaryDecision a, IrUnaryDecision b) => a.Folded == b.Folded && a.Helper == b.Helper &&
            SameType(a.NarrowEnumType, b.NarrowEnumType) && SameType(a.PromotedType, b.PromotedType) &&
            a.ConvertsOperand == b.ConvertsOperand,
        (IrCompoundDecision a, IrCompoundDecision b) => a.FloatingRemainder == b.FloatingRemainder &&
            a.Helper == b.Helper && a.Site == b.Site && a.ShiftMask == b.ShiftMask &&
            SameType(a.Narrowing, b.Narrowing) && a.OperatorType == b.OperatorType &&
            a.ConvertsValue == b.ConvertsValue,
        (IrConditionalDecision a, IrConditionalDecision b) => SameType(a.PromotedType, b.PromotedType) &&
            a.ConvertsWhenTrue == b.ConvertsWhenTrue && a.ConvertsWhenFalse == b.ConvertsWhenFalse,
        (IrConstantDecision a, IrConstantDecision b) => SameType(a.TypeAtUse, b.TypeAtUse),
        (IrConversionDecision a, IrConversionDecision b) => a.Form == b.Form && a.Helper == b.Helper &&
            a.NeedsCast == b.NeedsCast && a.Folded == b.Folded,
        (IrElementDecision a, IrElementDecision b) => a.Check == b.Check && a.Site == b.Site &&
            a.IndexNeedsOverflowCheck == b.IndexNeedsOverflowCheck,
        (IrNullTestDecision a, IrNullTestDecision b) => a.Form == b.Form &&
            a.SkippedConversions == b.SkippedConversions && a.OperandIsStackArrayView == b.OperandIsStackArrayView,
        (IrCoalesceDecision a, IrCoalesceDecision b) => a.LeftForm == b.LeftForm &&
            a.CastsToResult == b.CastsToResult && a.LeftIsStackArrayView == b.LeftIsStackArrayView,
        (IrStepDecision a, IrStepDecision b) => a.Helper == b.Helper && a.UndoHelper == b.UndoHelper &&
            SameType(a.Narrowing, b.Narrowing),
        _ when left.GetType() == right.GetType() =>
            throw new InvalidOperationException($"No comparison for the decision {left.GetType().Name}."),
        _ => false
    };

    private static bool SameCall(IrCallDecision a, IrCallDecision b)
    {
        if (a.Target != b.Target || a.Claim != b.Claim || a.Arguments.Length != b.Arguments.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Arguments.Length; i++)
        {
            var left = a.Arguments[i];
            var right = b.Arguments[i];
            if (!SameType(left.ConvertedTo, right.ConvertedTo) || left.Check.Kind != right.Check.Kind ||
                left.Check.ArraySite != right.Check.ArraySite ||
                left.Check.StructChecks.Length != right.Check.StructChecks.Length)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameType(ITypeSymbol? left, ITypeSymbol? right) =>
        SymbolEqualityComparer.Default.Equals(left, right);
}
