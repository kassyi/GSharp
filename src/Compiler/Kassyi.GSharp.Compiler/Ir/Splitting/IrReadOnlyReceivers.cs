using Kassyi.GSharp.Compiler.Ir.Expressions;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Ir.Splitting;

/// <summary>
/// The struct receivers that C# copies before a call: a read-only variable whose method or accessor is not
/// <see langword="readonly"/> is called on a copy taken where the receiver is evaluated (C# §12.8.10.2: a hidden copy
/// protects the variable).
/// </summary>
/// <remarks>
/// The builder makes such a receiver a <see cref="IrCategory.Location"/> (it looks at the member, not at the variable),
/// so a split in the arguments would make the call see what the split wrote. The planner spills the receiver as the
/// value that C# copies, before the arguments; a ref struct receiver, which no temporary can hold, still leaves the call
/// to the syntax-based lowering (<see cref="IrSpillFallback.ReadOnlyVariableReceiver"/>).
/// </remarks>
internal static class IrReadOnlyReceivers
{
    /// <summary>
    /// Whether C# calls <paramref name="member"/> on a copy of <paramref name="receiver"/> that the IR does not show:
    /// the receiver is a struct location that is a read-only variable and the member is not <see langword="readonly"/>.
    /// </summary>
    /// <param name="receiver">The receiver of the call.</param>
    /// <param name="member">The method or accessor called.</param>
    /// <param name="enclosing">
    /// The method the call is in, or <see langword="null"/> to treat every <see langword="readonly"/> field as read-only
    /// (a superset: a field written in a constructor counts as read-only too).
    /// </param>
    public static bool IsCopiedBeforeTheCall(IrExpression? receiver, IMethodSymbol? member, IMethodSymbol? enclosing) =>
        receiver is { Category: IrCategory.Location, Type: { IsValueType: true } type } &&
        member is { IsReadOnly: false, IsStatic: false } &&
        !type.IsReadOnly &&
        IsReadOnlyVariable(receiver, enclosing);

    /// <summary>
    /// Whether <paramref name="location"/> is a variable C# does not let a member write: an <see langword="in"/> or
    /// <see langword="ref readonly"/> parameter or local, <see langword="this"/> of a <see langword="readonly"/>
    /// member, a <see langword="readonly"/> field (except one of the struct read through <see langword="this"/> in a
    /// constructor of that struct, which the constructor may write), a field of such a struct variable, a reference
    /// returned as <see langword="ref readonly"/>, or a <see langword="ref"/> conditional with a readonly branch.
    /// </summary>
    /// <remarks>
    /// A <see langword="foreach"/> or <see langword="using"/> local and a pattern variable have <see cref="RefKind.None"/>
    /// and are not read-only here: C# forbids assigning them or passing them as <see langword="ref"/>, but a method called
    /// on them receives the variable itself, not a copy. A <c>foreach (ref readonly ...)</c> variable is a
    /// <see cref="RefKind.RefReadOnly"/> local and is included.
    /// </remarks>
    /// <param name="location">The location read.</param>
    /// <param name="enclosing">
    /// The method <paramref name="location"/> is in, or <see langword="null"/> to treat every <see langword="readonly"/>
    /// field as read-only.
    /// </param>
    public static bool IsReadOnlyVariable(IrExpression location, IMethodSymbol? enclosing) => location switch
    {
        IrVariableReference { Variable.RefKind: RefKind.In or RefKind.RefReadOnlyParameter or RefKind.RefReadOnly } => true,
        IrFieldReference { Field.IsReadOnly: true } field => !IsWrittenInConstructor(field, enclosing),
        IrFieldReference { Receiver: { Type.IsValueType: true } receiver } => IsReadOnlyVariable(receiver, enclosing),
        IrCall { Method.ReturnsByRefReadonly: true } => true,
        IrPropertyReference { Property.ReturnsByRefReadonly: true } => true,
        IrConditional { IsRef: true } conditional => conditional.Condition.ConstantValue switch
        {
            { HasValue: true, Value: true } => IsReadOnlyVariable(conditional.WhenTrue, enclosing),
            { HasValue: true, Value: false } => IsReadOnlyVariable(conditional.WhenFalse, enclosing),
            _ => IsReadOnlyVariable(conditional.WhenTrue, enclosing) ||
                 IsReadOnlyVariable(conditional.WhenFalse, enclosing)
        },
        IrOpaqueExpression { Operation: IInlineArrayAccessOperation inlineArray } =>
            ReadOnlyReceivers.IsReadOnlyVariable(inlineArray),
        _ => false
    };

    // C# lets a constructor of a struct write its readonly fields through this, so no copy protects them there
    // (the syntax path's PropertyAccessorCall.IsWrittenInConstructor)
    private static bool IsWrittenInConstructor(IrFieldReference field, IMethodSymbol? enclosing) =>
        field.Receiver is IrVariableReference { Variable.Kind: IrVariableKind.This } &&
        enclosing is { MethodKind: MethodKind.Constructor } constructor &&
        constructor.ContainingType.IsEqualTo(field.Field.ContainingType);
}
