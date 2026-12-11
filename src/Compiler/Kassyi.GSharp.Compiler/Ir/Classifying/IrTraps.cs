using Kassyi.GSharp.Compiler.Analysis;
using Kassyi.GSharp.Compiler.Analysis.Checks;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Transpiler.Helpers.Numeric;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Ir.Classifying;

/// <summary>
/// Whether evaluating an IR expression may raise a run-time error: ExpressionTraps over the IR.
/// </summary>
internal static class IrTraps
{
    public static bool MayTrap(IrExpression expression) => MayTrap(expression, IrTrapReading.Undecided);

    /// <summary>
    /// Whether evaluating <paramref name="expression"/> may raise a run-time error; with
    /// <see cref="IrTrapReading.Decided"/> the decisions of the nodes are read as well.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="reading"/> is <see cref="IrTrapReading.Decided"/> and a node it reads has not been decided.
    /// </exception>
    public static bool MayTrap(IrExpression expression, IrTrapReading reading) =>
        reading == IrTrapReading.Decided
            ? IrNodeChildren.Exists(expression, static node => node is IrExpression e && !IsTrapFreeDecided(e))
            : IrNodeChildren.Exists(expression, static node => node is IrExpression e && !IsTrapFree(e));

    public static bool MayTrapBeforeStore(IrExpression target) =>
        MayTrapBeforeStore(target, IrTrapReading.Undecided);

    /// <summary>
    /// Whether evaluating the assignment target <paramref name="target"/> may raise a run-time error before the value
    /// is stored (an array element is checked at the store); <paramref name="reading"/> as in
    /// <see cref="MayTrap(IrExpression, IrTrapReading)"/>.
    /// </summary>
    public static bool MayTrapBeforeStore(IrExpression target, IrTrapReading reading) =>
        target is IrElementReference { Receiver.Type: IArrayTypeSymbol } element
            ? MayTrap(element.Receiver, reading) || element.Index.Type?.SpecialType == SpecialType.System_UInt64 ||
              MayTrap(element.Index, reading)
            : MayTrap(target, reading);

    /// <summary>
    /// Whether evaluating <paramref name="expression"/> runs a check that the emitted C++ writes:
    /// <see cref="MayTrap(IrExpression, IrTrapReading)"/> without the errors that no writer checks yet (the value of a
    /// <c>Nullable&lt;T&gt;</c>), as <see cref="ExpressionTraps.EmitsCheck"/> over the IR.
    /// </summary>
    public static bool EmitsCheck(IrExpression expression, IrTrapReading reading) =>
        reading == IrTrapReading.Decided
            ? IrNodeChildren.Exists(
                expression, static node => node is IrExpression e && !IsTrapFreeDecided(e) && !IsUnchecked(e))
            : IrNodeChildren.Exists(
                expression, static node => node is IrExpression e && !IsTrapFree(e) && !IsUnchecked(e));

    /// <summary>
    /// Whether evaluating the assignment target <paramref name="target"/> runs a check that the emitted C++ writes before
    /// the value is stored: <see cref="MayTrapBeforeStore(IrExpression, IrTrapReading)"/> without the errors that no
    /// writer checks yet.
    /// </summary>
    public static bool EmitsCheckBeforeStore(IrExpression target, IrTrapReading reading) =>
        target is IrElementReference { Receiver.Type: IArrayTypeSymbol } element
            ? EmitsCheck(element.Receiver, reading) || element.Index.Type?.SpecialType == SpecialType.System_UInt64 ||
              EmitsCheck(element.Index, reading)
            : EmitsCheck(target, reading);

    // The errors C# defines that no writer checks yet: the members of a Nullable<T> (Value, HasValue), the conversion
    // that unwraps one, the access through a pointer (*p, p[i]; an opaque node, whose operands are read from its
    // operation) and the index of a SharedMemory<T>. Remove a line when its writer starts to check the error.
    private static bool IsUnchecked(IrExpression expression) => expression switch
    {
        IrPropertyReference { Property.ContainingType.OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } => true,
        IrPropertyReference { Property: { IsIndexer: true, ContainingType: var container } } =>
            container.IsSharedMemoryType(),
        IrConversion c =>
            c.Conversion.Method is null && (!c.Conversion.IsChecked || IsImplicitNumeric(c)) &&
            ExpressionTraps.UnwrapsNullable(c.Operand.Type, c.Type),
        IrOpaqueExpression { Operation: { } operation } =>
            ExpressionTraps.IsPointerAccess(operation) && !ExpressionTraps.OperandsEmitCheck(operation),
        _ => false
    };

    // A member of an array throws only when the decision checks its receiver; every other node follows the rules of
    // its kind
    private static bool IsTrapFreeDecided(IrExpression expression) => expression switch
    {
        // Another form is only a local sized by its declaration or a stack array: non-null, as the syntax rules prove
        IrPropertyReference { Property.ContainingType.SpecialType: SpecialType.System_Array } p =>
            ExpressionTraps.IsTrapFreeProperty(p.Property) &&
            p.Decided is not { Form: IrMemberForm.ArrayMember, ReceiverSite: not null },
        _ => IsTrapFree(expression)
    };

    private static bool IsTrapFree(IrExpression expression) => expression switch
    {
        IrConstant or IrVariableReference or IrDefaultValue or IrConditional or IrDiscard or
            IrInitializedObject => true,
        IrFieldReference f => !MayRaiseOnNullReceiver(f.Receiver),
        IrAssignment => true,
        IrLogical => true,
        IrNullTest => true,
        IrSequence => true,
        IrPropertyReference p =>
            ExpressionTraps.IsTrapFreeProperty(p.Property) &&
            p.Property.ContainingType.SpecialType != SpecialType.System_Array &&
            !MayRaiseOnNullReceiver(p.Receiver),
        IrBinary b =>
            b.Operator is { Method: null, IsChecked: false } &&
            (!ExpressionTraps.IsIntegerDivision(b.Operator.Kind, b.Type) || !MayFailDivision(b)),
        IrCompoundAssignment c =>
            c.Operator is { Method: null, IsChecked: false } &&
            c.InConversion != IrConversionKind.UserDefined &&
            c.OutConversion != IrConversionKind.UserDefined &&
            !MayFailCompoundDivision(c),
        IrIncrement i => i.OperatorMethod == null && !i.IsChecked,
        IrUnary u => u.Operator is { Method: null, IsChecked: false },
        // An implicit numeric conversion never overflows, so it is checked only in name
        IrConversion c =>
            c.Conversion.Method is null && (!c.Conversion.IsChecked || IsImplicitNumeric(c)) &&
            !ExpressionTraps.UnwrapsNullable(c.Operand.Type, c.Type),
        // A call is a check unless its callee cannot throw (DeviceFunctionTraps), which the classify pass decided; a
        // call it has not seen keeps the rule of math alone
        IrCall call => !MayRaiseOnNullReceiver(call.Receiver) &&
                       (ExpressionTraps.IsFloatingPointMath(call.Method) ||
                        call.Classification is { IsClassified: true, MayThrow: false }),
        _ => false
    };

    // A member read through a receiver of a reference type raises NullReferenceException when it is null, as
    // ExpressionTraps.MayRaiseOnNullReceiver says of the operation; this and the object of an initializer hold a value
    private static bool MayRaiseOnNullReceiver(IrExpression? receiver) =>
        receiver is not (null or IrInitializedObject or IrVariableReference { Variable.Kind: IrVariableKind.This }) &&
        ExpressionTraps.MayHoldNullReference(receiver.Type, receiver.ConstantValue);

    // A numeric conversion of a kind C# makes implicitly, whether the source writes a cast or not
    private static bool IsImplicitNumeric(IrConversion conversion) =>
        conversion.Conversion.Kind == IrConversionKind.Numeric &&
        IrImplicitNumericConversions.Exists(conversion.Operand.Type, conversion.Type);

    private static bool MayFailDivision(IrBinary binary)
    {
        var type = binary.Type?.SpecialType ?? SpecialType.None;
        if (IntegerRange.OfType(type) is null)
        {
            return ExpressionTraps.MayFailDivision(type, null, null, binary.Right.ConstantValue);
        }

        return ExpressionTraps.MayFailDivision(
            type, IrRanges.Of(binary.Left), IrRanges.Of(binary.Right), binary.Right.ConstantValue);
    }

    private static bool MayFailCompoundDivision(IrCompoundAssignment compound)
    {
        if (compound.Operator.Kind is not (BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder))
        {
            return false;
        }

        var type = IntegerSemantics.GetCompoundOperatorType(
            compound.Operator.Kind, compound.Target.Type, compound.Value.Type);
        if (type != SpecialType.None)
        {
            return ExpressionTraps.MayFailCompoundDivision(
                type, false, IrRanges.Of(compound.Target), IrRanges.Of(compound.Value), compound.Value.ConstantValue);
        }

        var targetOrValueIsInteger =
            ExpressionTraps.IsInteger(compound.Target.Type) || ExpressionTraps.IsInteger(compound.Value.Type);
        return ExpressionTraps.MayFailCompoundDivision(
            type, targetOrValueIsInteger, null, null, compound.Value.ConstantValue);
    }
}
