using System.Numerics;
using Kassyi.GSharp.Compiler.Analysis.Checks;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Whether evaluating an expression may raise a run-time error that C# defines (an exception): an integer division or
/// remainder by a divisor that may be zero or -1, checked arithmetic or a checked conversion, the value of a
/// <c>Nullable&lt;T&gt;</c> converted to <c>T</c>, a member of an array that may be null (<c>Length</c>), a member read
/// through any other reference that may be null (<c>s.Length</c> of a <c>string</c> parameter), an element
/// access, a call (other than floating-point math, which leaves out <c>Clamp</c>, and a call of a function that cannot
/// throw, <see cref="DeviceFunctionTraps"/>), an object creation, a computed property (a static one with a body
/// included), a user-defined operator or conversion, or a throw. Any operation this class does not list may trap.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] A rewrite that skips the evaluation of an expression (a fused StackLinq Skip that narrows the range instead of
/// calling the selector for the elements it drops) is valid only when the expression neither writes
/// (<see cref="ExpressionEffects"/>) nor traps: C# raises the error, so the native, managed and checked CUDA builds
/// must raise it too.
/// </para>
/// <para>
/// [WHY] The C# order of evaluation decides whether a write happens before an exception (#1786 (a throwing check in a
/// later operand runs before an earlier call on MSVC)): <see cref="ExpressionEffects.MayThrow"/> is this answer, and
/// <see cref="ExpressionEffects.ThrowInterferesWith"/> orders a trap against a write to memory.
/// <see cref="EmitsCheck"/> is the part of this answer that the emitted C++ checks; two operands that both have it keep
/// the C# order (<see cref="ExpressionEffects.CheckInterferesWith"/>).
/// </para>
/// </remarks>
internal static class ExpressionTraps
{
    /// <summary>Whether evaluating <paramref name="expression"/> may raise a run-time error.</summary>
    public static bool MayTrap(ExpressionSyntax expression, SemanticModel model) =>
        MayTrap(expression, model, written: false);

    /// <summary>
    /// Whether evaluating <paramref name="expression"/> runs a check that the emitted C++ writes: <see cref="MayTrap"/>
    /// without the errors that no writer checks yet (the value of a <c>Nullable&lt;T&gt;</c>).
    /// </summary>
    public static bool EmitsCheck(ExpressionSyntax expression, SemanticModel model) =>
        MayTrap(expression, model, written: true);

    // written: leave out the errors that no writer checks yet (IsUnchecked)
    private static bool MayTrap(ExpressionSyntax expression, SemanticModel model, bool written)
    {
        if (HasLoweredArrayCheck(expression))
        {
            return true;
        }

        return GetOperation(expression, model) is { } operation
            ? MayTrap(WithImplicitConversion(operation), written)
            : MayTrapUnresolved(expression, model, written);
    }

    /// <summary>
    /// Whether evaluating <paramref name="target"/>, the target of a simple assignment, to its location may raise a
    /// run-time error before the right operand is evaluated: the traps of its receiver and index, without the null and
    /// bounds check of an array element, which C# makes when it stores the value (C# spec §12.21.2: the array instance
    /// and the index are evaluated, then the right operand, then the element is checked). The CLR does the same for an
    /// element of every type, a struct included (<c>ThrowOrderDifferentialTests</c>).
    /// </summary>
    public static bool MayTrapBeforeStore(ExpressionSyntax target, SemanticModel model) =>
        MayTrapBeforeStore(target, model, written: false);

    /// <summary>
    /// Whether evaluating <paramref name="target"/>, the target of a simple assignment, to its location runs a check that
    /// the emitted C++ writes before the right operand is evaluated: <see cref="MayTrapBeforeStore"/> without the errors
    /// that no writer checks yet.
    /// </summary>
    public static bool EmitsCheckBeforeStore(ExpressionSyntax target, SemanticModel model) =>
        MayTrapBeforeStore(target, model, written: true);

    private static bool MayTrapBeforeStore(ExpressionSyntax target, SemanticModel model, bool written)
    {
        // (a[i]) = v stores like a[i] = v: the element is checked at the store, after the value
        target = target.UnwrapParentheses();
        if (HasLoweredArrayCheck(target))
        {
            return true;
        }

        if (GetOperation(target, model) is not { } operation)
        {
            return MayTrapUnresolved(target, model, written);
        }

        if (operation is not IArrayElementReferenceOperation element)
        {
            return MayTrap(operation, written);
        }

        if (MayTrap(element.ArrayReference, written))
        {
            return true;
        }

        foreach (var index in element.Indices)
        {
            // An index that C# converts to ulong (a ulong, a nuint or a type with an implicit conversion to ulong) is
            // checked with conv.ovf.i.un when it is evaluated, before the right side of a simple assignment (#1988,
            // #2152); Type is the type after that conversion
            if (index.Type?.SpecialType == SpecialType.System_UInt64 || MayTrap(index, written))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MayTrap(IOperation operation, bool written)
    {
        // A lambda is not evaluated where it is written: creating it raises nothing, its body runs when it is called
        if (operation is IAnonymousFunctionOperation or
            IDelegateCreationOperation { Target: IAnonymousFunctionOperation })
        {
            return false;
        }

        // x is null and x is not null compare with null, which raises nothing; only the operand may trap
        if (operation is IIsPatternOperation { Pattern: var pattern } test && IsNullPattern(pattern))
        {
            return MayTrap(test.Value, written);
        }

        if (!IsTrapFree(operation) && !(written && IsUnchecked(operation)))
        {
            return true;
        }

        foreach (var child in operation.ChildOperations)
        {
            if (MayTrap(child, written))
            {
                return true;
            }
        }

        return false;
    }

    // The constant null pattern, or not null
    private static bool IsNullPattern(IPatternOperation pattern) => pattern switch
    {
        IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } } => true,
        INegatedPatternOperation { Pattern: var negated } => negated is IConstantPatternOperation
        {
            Value.ConstantValue: { HasValue: true, Value: null }
        },
        _ => false
    };

    // The operation of expression, or null for a node that lowering synthesized: a node without an operation, or one
    // whose original-span annotation leads to a node of another kind (the frame variable __gsharp_ctx->x of the
    // declarator x = <initializer>)
    private static IOperation? GetOperation(ExpressionSyntax expression, SemanticModel model) =>
        model.GetSafeOperation(expression) is { } operation && operation.Syntax.RawKind == expression.RawKind
            ? operation
            : null;

    // The implicit conversion C# applies to the operand shares its syntax with the operand, and a user-defined
    // op_Implicit may throw (an implicit wrap into a Nullable may hold it as its operand, with the same syntax). The
    // operation of a lowered copy belongs to the original node, so the syntax is compared with the operation's
    private static IOperation WithImplicitConversion(IOperation operation)
    {
        while (operation.Parent is IConversionOperation { IsImplicit: true } conversion &&
               conversion.Syntax == operation.Syntax)
        {
            operation = conversion;
        }

        return operation;
    }

    // A node that lowering synthesized, which has no operation: a temporary or a variable of the frame
    // (__gsharp_ctx->x) reads a variable of the thread, which raises nothing; any other node may trap. Parentheses and
    // the null-forgiving operator x!, which have no operation of their own, evaluate their operand and add nothing
    private static bool MayTrapUnresolved(ExpressionSyntax expression, SemanticModel model, bool written) =>
        expression switch
    {
        IdentifierNameSyntax or LiteralExpressionSyntax => false,
        ParenthesizedExpressionSyntax parenthesized => MayTrap(parenthesized.Expression, model, written),
        PostfixUnaryExpressionSyntax suppressed when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression) =>
            MayTrap(suppressed.Operand, model, written),
        MemberAccessExpressionSyntax access when MemberEffects.IsFrameAccess(access) => false,
        _ => true
    };

    // The source of a lowered foreach, which the transpiler reads through the null check of an array
    // (ArrayNullCheck.TryAppendAnnotatedCheck), while its original node is the array alone
    private static bool HasLoweredArrayCheck(ExpressionSyntax expression) =>
        expression.ContainsAnnotations &&
        (HasAnnotatedNode(expression, LoweringAnnotations.ArrayNullCheckAnnotationKind) ||
         HasAnnotatedNode(expression, LoweringAnnotations.SegmentCheckAnnotationKind));

    private static bool HasAnnotatedNode(ExpressionSyntax expression, string kind) =>
        expression
            .GetAnnotatedNodes(kind)
            .AsStackEnumerable()
            .Any();

    // The operation itself, not its operands
    internal static bool IsTrapFree(IOperation operation) => operation switch
    {
        ILiteralOperation or ILocalReferenceOperation or IParameterReferenceOperation or IDefaultValueOperation or
            IParenthesizedOperation or IConditionalOperation or IArgumentOperation or IInstanceReferenceOperation or
            ISimpleAssignmentOperation or IDeclarationExpressionOperation or IDiscardOperation => true,
        IFieldReferenceOperation field => !MayRaiseOnNullReceiver(field.Instance),
        IPropertyReferenceOperation { Property: var property } reference =>
            IsTrapFreeProperty(property) && !ReadsArrayThatMayBeNull(reference) &&
            !MayRaiseOnNullReceiver(reference.Instance),
        IBinaryOperation binary =>
            binary is { OperatorMethod: null, IsChecked: false } &&
            !MayFailDivision(binary.OperatorKind, binary.Type, binary.LeftOperand, binary.RightOperand),
        ICompoundAssignmentOperation compound =>
            compound is
            {
                OperatorMethod: null, IsChecked: false, InConversion.IsUserDefined: false,
                OutConversion.IsUserDefined: false
            } &&
            !MayFailCompoundDivision(compound),
        IIncrementOrDecrementOperation step => step is { OperatorMethod: null, IsChecked: false },
        IUnaryOperation unary => unary is { OperatorMethod: null, IsChecked: false },
        // An implicit numeric conversion never overflows, so it is checked only in name
        IConversionOperation conversion =>
            conversion.OperatorMethod is null &&
            (!conversion.IsChecked || conversion.Conversion is { IsImplicit: true, IsNumeric: true }) &&
            !UnwrapsNullable(conversion),
        // A call is a check unless its callee, which may be a function with a body, cannot throw
        IInvocationOperation invocation => !MayRaiseOnNullReceiver(invocation.Instance) &&
                                           (IsFloatingPointMath(invocation.TargetMethod) ||
                                            (invocation.SemanticModel?.Compilation is { } compilation &&
                                             !DeviceFunctionTraps.CallMayThrow(invocation.TargetMethod, compilation))),
        _ => false
    };

    // The errors C# defines that no writer checks yet: the members of a Nullable<T> (Value, HasValue), the conversion
    // that unwraps one, the access through a pointer (*p, p[i]) and the index of a SharedMemory<T>. Remove a line when
    // its writer starts to check the error.
    private static bool IsUnchecked(IOperation operation) => operation switch
    {
        IPropertyReferenceOperation { Property.ContainingType.OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } => true,
        IPropertyReferenceOperation { Property: { IsIndexer: true, ContainingType: var container } } =>
            container.IsSharedMemoryType(),
        IConversionOperation conversion =>
            conversion.OperatorMethod is null &&
            (!conversion.IsChecked || conversion.Conversion is { IsImplicit: true, IsNumeric: true }) &&
            UnwrapsNullable(conversion),
        _ => IsPointerAccess(operation)
    };

    /// <summary>
    /// Whether <paramref name="operation"/> reads through a pointer: <c>*p</c>, <c>p[i]</c> or the <c>*p</c> of
    /// <c>p-&gt;F</c>, which Roslyn gives as an operation of kind <see cref="OperationKind.None"/>.
    /// </summary>
    internal static bool IsPointerAccess(IOperation operation) =>
        Extensions.OperationExtensions.IsPointerDereference(operation);

    /// <summary>
    /// Whether an operand of <paramref name="operation"/> runs a check that the emitted C++ writes: the operation
    /// itself is not looked at (the IR leaves an access through a pointer opaque).
    /// </summary>
    internal static bool OperandsEmitCheck(IOperation operation)
    {
        foreach (var child in operation.ChildOperations)
        {
            if (MayTrap(child, written: true))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a property access has no trap of its own (not an indexer, and stored or intrinsic).</summary>
    internal static bool IsTrapFreeProperty(IPropertySymbol property) =>
        !property.IsIndexer && IsStoredOrIntrinsic(property);

    // A field-like property, or the length of an array or span: a computed property runs its getter
    private static bool IsStoredOrIntrinsic(IPropertySymbol property) =>
        (!StructAbiMembers.HasAccessorFunctions(property) && !IsStaticComputedProperty(property)) ||
        property.ContainingType.SpecialType == SpecialType.System_Array ||
        (property.GetMethod is { } getter && DeviceIntrinsicEffects.IsPureIntrinsic(getter));

    /// <summary>
    /// Whether <paramref name="property"/> is a static property of this compilation whose accessors have a body of
    /// their own (<c>static int Bad { get { throw null; } }</c>, <c>static int Zero =&gt; 0;</c>): it runs its getter
    /// as a computed property does, which <see cref="StructAbiMembers.HasAccessorFunctions"/> does not say of a static
    /// property.
    /// </summary>
    internal static bool IsStaticComputedProperty(IPropertySymbol property) =>
        property is { IsStatic: true, IsIndexer: false, IsImplicitlyDeclared: false, GetMethod: not null } &&
        !property.DeclaringSyntaxReferences.IsEmpty &&
        !MemberEffects.IsIntrinsicProperty(property) &&
        !StructAbiMembers.AreAccessorsAutoImplemented(property);

    /// <summary>
    /// Whether a read of <paramref name="property"/> runs a getter: a computed property of a struct, or a static one
    /// with a body.
    /// </summary>
    internal static bool IsComputedProperty(IPropertySymbol property) =>
        !property.IsIndexer && (StructAbiMembers.HasAccessorFunctions(property) || IsStaticComputedProperty(property));

    /// <summary>
    /// Whether a member read through <paramref name="instance"/> raises <see cref="NullReferenceException"/> in C#
    /// when the receiver is null: a receiver of a reference type that no form proves non-null. An array is the
    /// business of <see cref="ArrayNullCheck"/> (<see cref="ReadsArrayThatMayBeNull"/>); <c>this</c>, the instance
    /// that a conditional access has tested, a constant other than null and a value type hold a value.
    /// </summary>
    internal static bool MayRaiseOnNullReceiver(IOperation? instance) =>
        instance is not (null or IInstanceReferenceOperation or IConditionalAccessInstanceOperation) &&
        MayHoldNullReference(instance.Type, instance.ConstantValue);

    /// <summary>
    /// Whether a receiver of <paramref name="type"/> with <paramref name="constantValue"/> may be a null reference: a
    /// reference type or a type parameter that is neither an array (<see cref="ArrayNullCheck"/> decides it) nor a
    /// non-null constant (a string literal).
    /// </summary>
    internal static bool MayHoldNullReference(ITypeSymbol? type, Optional<object?> constantValue) =>
        type is { IsValueType: false, TypeKind: not (TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Array) } &&
        constantValue is not { HasValue: true, Value: not null };

    // a.Length of an array that may be null: C# raises NullReferenceException, and G# checks it (ArrayNullCheck)
    private static bool ReadsArrayThatMayBeNull(IPropertyReferenceOperation reference) =>
        reference.Property.ContainingType.SpecialType == SpecialType.System_Array &&
        reference.Instance is { Syntax: ExpressionSyntax receiver, SemanticModel: { } model } &&
        ArrayNullCheck.NeedsCheck(receiver, model);

    /// <summary>Whether a conversion unboxes or unwraps a Nullable&lt;T&gt; to its value type.</summary>
    internal static bool UnwrapsNullable(ITypeSymbol? operandType, ITypeSymbol? type) =>
        IsNullable(operandType) && !IsNullable(type);

    // (int)n of an int? n: C# raises InvalidOperationException when n has no value
    private static bool UnwrapsNullable(IConversionOperation conversion) =>
        UnwrapsNullable(conversion.Operand.Type, conversion.Type);

    private static bool IsNullable(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };

    /// <summary>Whether a binary operator is an integer division or remainder, before ranges are read.</summary>
    internal static bool IsIntegerDivision(BinaryOperatorKind kind, ITypeSymbol? operatorType) =>
        kind is BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder && IsInteger(operatorType);

    /// <summary>Whether an integer division or remainder may fail by zero divisor or overflow.</summary>
    internal static bool MayFailDivision(SpecialType operatorType, IntegerRange? dividend, IntegerRange? divisor,
        Optional<object?> divisorConstant) =>
        IntegerRange.OfType(operatorType) is null
            ? !IsConstantOtherThanZeroOrMinusOne(divisorConstant)
            : DivisionCheckRule.MayThrow(IntegerSemantics.DecideDivision(dividend, divisor, operatorType));

    // x / y and x % y of an integer type, as the divisor check decides it (DivisionCheckRule, the definition the
    // transpiler writes from): y == 0 raises DivideByZeroException; MinValue / -1, whose GPU result G# gives, is
    // counted with it. A native-sized integer (nint, nuint) is taken without a range: it may fail unless its divisor is
    // a constant other than 0 and -1
    private static bool MayFailDivision(BinaryOperatorKind kind, ITypeSymbol? operatorType, IOperation dividend,
        IOperation divisor)
    {
        if (!IsIntegerDivision(kind, operatorType))
        {
            return false;
        }

        var type = operatorType?.SpecialType ?? SpecialType.None;
        if (IntegerRange.OfType(type) is null)
        {
            return MayFailDivision(type, null, null, divisor.ConstantValue);
        }

        return MayFailDivision(type, OperationRanges.Of(dividend), OperationRanges.Of(divisor), divisor.ConstantValue);
    }

    /// <summary>Whether a compound assignment division or remainder may fail by zero divisor or overflow.</summary>
    internal static bool MayFailCompoundDivision(SpecialType operatorType, bool targetOrValueIsInteger,
        IntegerRange? target, IntegerRange? value, Optional<object?> valueConstant)
    {
        if (operatorType != SpecialType.None)
        {
            return DivisionCheckRule.MayThrow(IntegerSemantics.DecideDivision(target, value, operatorType));
        }

        return targetOrValueIsInteger && !IsConstantOtherThanZeroOrMinusOne(valueConstant);
    }

    // x /= y and x %= y: the division of the operator type of the assignment (the promotion of the target and the
    // value)
    private static bool MayFailCompoundDivision(ICompoundAssignmentOperation compound)
    {
        if (compound.OperatorKind is not (BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder))
        {
            return false;
        }

        var type = IntegerSemantics.GetCompoundOperatorType(compound);
        if (type != SpecialType.None)
        {
            return MayFailCompoundDivision(type, false, OperationRanges.Of(compound.Target),
                OperationRanges.Of(compound.Value), compound.Value.ConstantValue);
        }

        var targetOrValueIsInteger = IsInteger(compound.Target.Type) || IsInteger(compound.Value.Type);
        return MayFailCompoundDivision(type, targetOrValueIsInteger, null, null, compound.Value.ConstantValue);
    }

    private static bool IsConstantOtherThanZeroOrMinusOne(Optional<object?> divisorConstant) =>
        divisorConstant is { HasValue: true, Value: { } value } &&
        IntegerSemantics.TryGetInteger(value, out var constant) &&
        !constant.IsZero &&
        constant != BigInteger.MinusOne;

    internal static bool IsInteger(ITypeSymbol? type) =>
        type?.SpecialType is SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or
            SpecialType.System_UInt16 or SpecialType.System_Char or SpecialType.System_Int32 or
            SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or
            SpecialType.System_IntPtr or SpecialType.System_UIntPtr;

    // Math.Sqrt, MathF.Max, float.IsNaN ...: pure, and over floating-point values only, which raise nothing; Clamp is
    // left out: it throws ArgumentException when min is greater than max
    internal static bool IsFloatingPointMath(IMethodSymbol method) =>
        method.Name != "Clamp" &&
        DeviceIntrinsicEffects.IsPureIntrinsic(method) &&
        (IsFloatingPoint(method.ReturnType) || method.ReturnType.SpecialType == SpecialType.System_Boolean) &&
        method.Parameters
            .AsStackEnumerable()
            .All(static p => p.RefKind == RefKind.None && IsFloatingPoint(p.Type));

    internal static bool IsFloatingPoint(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_Single or SpecialType.System_Double;
}
