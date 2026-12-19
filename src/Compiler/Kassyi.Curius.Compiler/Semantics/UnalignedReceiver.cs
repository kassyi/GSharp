namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// A call of a member (a device function, a getter or a setter) on a struct that lies at an offset its alignment does
/// not divide (<see cref="UnalignedMemberPath"/>): the member's code reads the struct through <c>this</c> with the
/// struct's own alignment, which is CUDA error 716 at such an address. The call is made on an aligned copy instead: the
/// aligned struct around the receiver is bound (<see cref="Path"/>), the arguments are evaluated, the receiver is copied
/// out of it, the member is called on the copy, and the copy is stored back when the call may change it
/// (<see cref="WritesBack"/>), each step in the C# order (VB's copy-back of a <c>ByRef</c> argument, Roslyn's
/// <c>BoundByRefArgumentWithCopyBack</c>).
/// </summary>
/// <remarks>
/// C# calls the member on the receiver itself, so the copy gives the same result only when the call writes nothing, or
/// when nothing the callee can reach besides <c>this</c> is the receiver's memory: <see cref="UnalignedReceiverIsolation"/>
/// proves that, and a call it cannot prove is left as it was (it still faults on CUDA, but gives no wrong value). A
/// readonly receiver that C# copies itself (<see cref="CopiesFirst"/>) needs no proof.
/// </remarks>
/// <param name="Receiver">The receiver as written.</param>
/// <param name="Path">The aligned struct around the receiver and the fields from it to the receiver.</param>
/// <param name="WritesBack">Whether the copy is stored back after the call.</param>
/// <param name="CopiesFirst">
/// Whether the copy is taken before the arguments are evaluated: the defensive copy that C# makes of a readonly receiver
/// when it evaluates the receiver (C# spec §12.8.10.2), which nothing is stored back from.
/// </param>
internal readonly record struct UnalignedReceiver(
    ExpressionSyntax Receiver,
    UnalignedMemberPath Path,
    bool WritesBack,
    bool CopiesFirst)
{
    /// <summary>
    /// Plans the call of <paramref name="callee"/> with <paramref name="arguments"/> on <paramref name="receiver"/>:
    /// <see langword="false"/> when the receiver is aligned, when the struct around it is <c>this</c> outside a struct
    /// body (<paramref name="hasSelf"/>), when the callee returns or stores a reference that could point into the copy
    /// or takes an address, or when the copy could be seen.
    /// </summary>
    /// <param name="receiver">The receiver as written.</param>
    /// <param name="callee">The method called.</param>
    /// <param name="arguments">The arguments of the call.</param>
    /// <param name="isDefensiveCopy">
    /// The receiver is a readonly variable and the callee is not <c>readonly</c>: C# calls on a copy of it as well.
    /// </param>
    /// <param name="readOnlyCallee">The callee does not write its receiver (a <c>readonly</c> member, an <c>in this</c>).</param>
    /// <param name="model">The model of the call.</param>
    /// <param name="dialect">The dialect, whose layouts decide what is unaligned.</param>
    /// <param name="hasSelf">Whether <c>this</c> of a struct body can be bound.</param>
    /// <param name="plan">The plan.</param>
    /// <remarks>
    /// The receiver's path is found first, so an aligned call pays for no effect analysis
    /// (<see cref="DeviceFunctionEffects.Classify"/>).
    /// </remarks>
    public static bool TryPlanCall(ExpressionSyntax receiver, IMethodSymbol callee,
        SeparatedSyntaxList<ArgumentSyntax> arguments, bool isDefensiveCopy, bool readOnlyCallee,
        SemanticModel model, ITranspilerDialect dialect, bool hasSelf, out UnalignedReceiver plan)
    {
        plan = default;
        if (callee.RefKind != RefKind.None || EscapesTheCopy(callee.ReturnType) || HasEscapingParameter(callee) ||
            !TryFindPath(receiver, model, dialect, hasSelf, out var path) || MayKeepAnAddress(callee, model))
        {
            return false;
        }

        var writesNothing = DeviceFunctionEffects.Classify(callee, model.Compilation) == DeviceFunctionEffect.None;
        if (!isDefensiveCopy && !writesNothing &&
            !UnalignedReceiverIsolation.IsCallIsolated(receiver, path, callee, arguments, model))
        {
            return false;
        }

        var writesBack = !readOnlyCallee && !writesNothing && !isDefensiveCopy;
        plan = new UnalignedReceiver(receiver, path, writesBack, isDefensiveCopy);
        return true;
    }

    /// <summary>
    /// Plans a read of <paramref name="property"/> through its getter on <paramref name="receiver"/>; the copy is stored
    /// back when the getter may change its receiver and the receiver is a variable that C# does not copy itself
    /// (<paramref name="isDefensiveCopy"/>).
    /// </summary>
    public static bool TryPlanGetter(ExpressionSyntax receiver, IPropertySymbol property, bool isDefensiveCopy,
        SemanticModel model, ITranspilerDialect dialect, bool hasSelf, out UnalignedReceiver plan)
    {
        plan = default;
        if (property.GetMethod is not { } getter ||
            property.RefKind != RefKind.None || EscapesTheCopy(property.Type) ||
            !TryFindPath(receiver, model, dialect, hasSelf, out var path) || MayKeepAnAddress(getter, model))
        {
            return false;
        }

        // [WHY] Not PropertyAccessorCall.IsConstGetter: a readonly getter writes no field of this, but it may write
        // through an array or pointer it holds, which may be the receiver's own memory
        var writesNothing = DeviceFunctionEffects.Classify(getter, model.Compilation) == DeviceFunctionEffect.None;
        if (!isDefensiveCopy && !writesNothing &&
            !UnalignedReceiverIsolation.IsAccessorIsolated(receiver, path, property, model))
        {
            return false;
        }

        var writesBack = !getter.IsReadOnly && !writesNothing && !isDefensiveCopy &&
                         GetReceiverOperation(receiver, model).IsVariable();
        plan = new UnalignedReceiver(receiver, path, writesBack, isDefensiveCopy);
        return true;
    }

    /// <summary>
    /// Plans a call of the setter of <paramref name="property"/> (an assignment, a compound assignment or a step) on
    /// <paramref name="receiver"/>; the copy is stored back unless the receiver is a readonly variable.
    /// <paramref name="readsFirst"/> is true for a compound assignment and a step, which call the getter on the copy too.
    /// </summary>
    /// <remarks>
    /// [WHY] C# assigns through a setter on a readonly variable (an <c>in</c> parameter, <c>this</c> of a
    /// <c>readonly</c> member) only when the setter is <c>readonly</c>, which writes no field of its receiver, and calls a
    /// getter that is not <c>readonly</c> on a copy whose changes it discards: nothing is stored back, and the location,
    /// <c>const</c> in C++, is only read.
    /// </remarks>
    public static bool TryPlanSetter(ExpressionSyntax receiver, IPropertySymbol property, bool readsFirst,
        SemanticModel model, ITranspilerDialect dialect, bool hasSelf, out UnalignedReceiver plan)
    {
        plan = default;
        if (property.RefKind != RefKind.None || EscapesTheCopy(property.Type) ||
            !TryFindPath(receiver, model, dialect, hasSelf, out var path) ||
            MayKeepAnAddress(property.SetMethod, model) || (readsFirst && MayKeepAnAddress(property.GetMethod, model)) ||
            !UnalignedReceiverIsolation.IsAccessorIsolated(receiver, path, property, model))
        {
            return false;
        }

        var writesBack = GetReceiverOperation(receiver, model) is not { } operation ||
                         !ReadOnlyReceivers.IsReadOnlyVariable(operation);
        plan = new UnalignedReceiver(receiver, path, writesBack, CopiesFirst: false);
        return true;
    }

    // [WHY] Roslyn gives x! no operation of its own, only x
    private static IOperation? GetReceiverOperation(ExpressionSyntax receiver, SemanticModel model) =>
        model.GetSafeOperation(receiver.UnwrapParenthesesAndNullForgiving());

    // A value that may point into the copy, which ends with the call: a ref-like value (a span over a field) or a
    // pointer (the address of a field)
    private static bool EscapesTheCopy(ITypeSymbol type) => type.IsRefLikeType || type is IPointerTypeSymbol;

    // An out or ref parameter through which such a value may leave the call
    private static bool HasEscapingParameter(IMethodSymbol callee) =>
        callee.Parameters
            .AsStackEnumerable()
            .Any(static parameter => parameter.RefKind is RefKind.Out or RefKind.Ref && EscapesTheCopy(parameter.Type));

    // [WHY] A member that takes the address of a field of the copy may keep it past the call as a number, in an array or
    // in a struct, which no type in its signature shows
    private static bool MayKeepAnAddress(IMethodSymbol? member, SemanticModel model) =>
        member is not null && SuspensionAnalysis.ReachesAddressTaking(member, model.Compilation);

    // The path to bind: an unaligned receiver whose aligned struct can be named (this only inside a struct body), of a
    // type without volatile fields
    private static bool TryFindPath(ExpressionSyntax receiver, SemanticModel model, ITranspilerDialect dialect,
        bool hasSelf, out UnalignedMemberPath path) =>
        UnalignedMemberPath.TryFind(receiver, model, dialect, out path) && (path.Base is not null || hasSelf) &&
        model.GetTypeSymbol(receiver) is { } type &&
        !HasVolatileField(type, depth: 0, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));

    // [WHY] A member that reads a volatile field waits for another thread's write (a flag polled in a loop): on a copy it
    // would never see it, even though it writes nothing. A struct type is searched once: one that several fields hold
    // (a struct with two fields of a struct with two fields, ...) would otherwise be searched once per path, which grows
    // with the power of the depth. A struct at the depth limit counts as holding one, so the receiver is not copied: a
    // walk cut there ends the whole search in true, and a type marked as searched was therefore searched in full, which
    // a later visit at a shallower depth can rely on
    private static bool HasVolatileField(ITypeSymbol type, int depth, HashSet<ITypeSymbol> searched) =>
        depth >= MaxFieldDepth ||
        (searched.Add(type) &&
         type.GetMembers()
             .AsStackEnumerable()
             .Any((depth, searched), static (member, state) => member is IFieldSymbol { IsStatic: false } field &&
                 (field.IsVolatile ||
                  (field.Type is { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None } fieldType &&
                   HasVolatileField(fieldType, state.depth + 1, state.searched)))));

    // Deeper than any struct the layouts accept; a struct cannot contain itself
    private const int MaxFieldDepth = 32;
}
