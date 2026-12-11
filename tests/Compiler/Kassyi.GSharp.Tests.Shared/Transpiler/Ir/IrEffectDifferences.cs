#nullable enable
using Kassyi.GSharp.Compiler.Analysis;
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Classifying;
using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// The known differences between the effects of the IR (<c>IrEffects</c>) and of the syntax walk
/// (<see cref="ExpressionEffects"/>), each accepted only when the node has its shape and the two results differ by
/// exactly the reads and writes it names.
/// </summary>
internal static class IrEffectDifferences
{
    internal const string Less = "IR finds less";
    internal const string More = "IR finds more";

    /// <summary>The reason of a difference at <paramref name="node"/>, or <see langword="null"/>.</summary>
    public static string? Reason(IrExpression node, string kind, ExpressionEffects old, ExpressionEffects ir,
        Compilation compilation)
    {
        // An implicit user-defined conversion runs its operator where the operand is evaluated: the IR counts it on
        // the conversion, which has the span of the operand; the syntax walk counts it on the operation that holds
        // the operand, which the IR counts as well. An implicit wrap into a Nullable (an array to Memory<T>?) holds the
        // user-defined conversion as its operand, with the same span
        if (kind == More && IsImplicitUserDefined(node) && Differs(old, ir, throws: true))
        {
            return IrClassificationEquivalence.KnownPrefix +
                   "an implicit user-defined conversion throws at its operand";
        }

        if (node is IrConversion { IsImplicit: true, Operand.ConstantValue.HasValue: false } conversion)
        {
            // An implicit conversion has the span of its operand, which is not compared on its own
            node = conversion.Operand;
        }

        return kind switch
        {
            Less => LessReason(node, old, ir, compilation),
            More => MoreReason(node, old, ir),
            _ => null
        };
    }

    // An implicit user-defined conversion, alone or under an implicit wrap into a Nullable of exactly its type
    // (IsImplicit is IOperation.IsImplicit: the compiler inserted the node)
    private static bool IsImplicitUserDefined(IrExpression node) => node switch
    {
        IrConversion { IsImplicit: true, Conversion.Method: not null } => true,
        IrConversion
        {
            IsImplicit: true,
            Conversion: { Method: null, Kind: IrConversionKind.Nullable },
            Type: INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T,
                TypeArguments: [var underlying]
            },
            Operand: IrConversion { IsImplicit: true, Conversion.Method: not null } inner
        } => SymbolEqualityComparer.Default.Equals(inner.Type, underlying),
        _ => false
    };

    // The syntax walk counts more than the IR
    private static string? LessReason(IrExpression node, ExpressionEffects old, ExpressionEffects ir,
        Compilation compilation) => node switch
    {
        // The syntax walk takes a discard as a location in memory
        _ when HasDiscardOperand(node) && !WritesMemoryBelow(node, compilation) &&
               Differs(ir, old, writes: Memory()) =>
            IrClassificationEquivalence.KnownPrefix + "a discard is written by no one",
        // The syntax walk reads memory to find the location of this
        IrVariableReference { Variable.Kind: IrVariableKind.This } when Differs(ir, old, reads: Memory()) =>
            IrClassificationEquivalence.KnownPrefix + "the location of this reads nothing",
        // The syntax walk writes the variable of a by-value receiver of a reduced extension call
        IrCall { Method: { IsExtensionMethod: true, Parameters: [{ RefKind: RefKind.None }, ..] } } call
            when RootSymbol(call.Arguments[0].Value) is { } receiver && Differs(ir, old, writes: Variable(receiver)) =>
            IrClassificationEquivalence.KnownPrefix + "a by-value extension receiver is not written",
        // The syntax walk takes the member an object initializer assigns as a location in memory
        IrAssignment { Target: IrFieldReference { Receiver: IrInitializedObject } }
            when !WritesMemoryBelow(node, compilation) && Differs(ir, old, writes: Memory()) =>
            IrClassificationEquivalence.KnownPrefix + "an initializer writes the new value",
        // The syntax walk reads the location of a struct temporary (a call result, a creation) as memory
        IrFieldReference { Receiver: { Type.IsValueType: true } receiver }
            when !IrMemberEffects.IsVariable(receiver) && Differs(ir, old, reads: Memory()) =>
            IrClassificationEquivalence.KnownPrefix + "a field of a struct temporary reads no memory",
        // The syntax walk writes the location of a mutating call on a struct temporary (a field of a conditional or
        // assignment) as memory
        IrCall { Receiver: { Type.IsValueType: true } receiver }
            when !IrMemberEffects.IsVariable(receiver) && !WritesMemoryBelow(node, compilation) &&
                 Differs(ir, old, writes: Memory()) =>
            IrClassificationEquivalence.KnownPrefix + "a mutating call on a struct temporary writes no memory",
        // The syntax walk does not list nameof among the operations that raise nothing; it is a constant
        IrConstant or IrConversion { IsImplicit: true, Operand: IrConstant } when Differs(ir, old, throws: true) =>
            IrClassificationEquivalence.KnownPrefix + "a nameof is a constant",
        _ => null
    };

    // The IR counts more than the syntax walk
    private static string? MoreReason(IrExpression node, ExpressionEffects old, ExpressionEffects ir) => node switch
    {
        // The IR does not prove an array non-null yet
        IrPropertyReference { Property.ContainingType.SpecialType: SpecialType.System_Array }
            when Differs(old, ir, throws: true) =>
            IrClassificationEquivalence.KnownPrefix + "the IR does not prove an array non-null yet",
        // An operator macro is a call: it may read anything and is taken as writing memory; its target is not looked
        // at. The syntax passes see neither; the IR must have both, so that losing one of them is not taken for this
        IrUnary { Operator.Method: not null } or IrBinary { Operator.Method: not null }
            or IrCompoundAssignment { Operator.Method: not null } or IrIncrement { OperatorMethod: not null }
            when ir.Reads.Memory && ir.Writes.Memory && Differs(old, ir, reads: Memory(), writes: Memory()) =>
            IrClassificationEquivalence.KnownPrefix + "an operator macro is taken as reading and writing memory",
        _ => null
    };

    /// <summary>Whether the reads and writes of <paramref name="effects"/> lie within those of
    /// <paramref name="bound"/>.</summary>
    public static bool IsWithin(ExpressionEffects effects, ExpressionEffects bound) =>
        effects.Reads.IsSubsetOf(bound.Reads) && effects.Writes.IsSubsetOf(bound.Writes) &&
        (!effects.MayThrow || bound.MayThrow) && (!effects.EmitsCheck || bound.EmitsCheck);

    // narrow lies within wide, and wide within narrow plus exactly the given reads and writes
    private static bool Differs(ExpressionEffects narrow, ExpressionEffects wide, VariableSet reads = default,
        VariableSet writes = default, bool throws = false) =>
        IsWithin(narrow, wide) && IsWithin(wide, narrow.Union(new ExpressionEffects(reads, writes, throws)));

    private static VariableSet Memory() => new() { Memory = true };

    private static VariableSet Variable(ISymbol symbol)
    {
        var set = default(VariableSet);
        set.Add(symbol);
        return set;
    }

    // The local or by-value parameter a location belongs to, through fields of structs
    private static ISymbol? RootSymbol(IrExpression expression) => expression switch
    {
        IrVariableReference { Variable: { RefKind: RefKind.None, Symbol: { } symbol } } => symbol,
        IrFieldReference { Receiver: { Type.IsValueType: true } receiver } => RootSymbol(receiver),
        IrConversion { IsImplicit: true } conversion => RootSymbol(conversion.Operand),
        _ => null
    };

    // A discard as the target of an assignment or as an argument
    private static bool HasDiscardOperand(IrExpression node) => node switch
    {
        IrAssignment { Target: IrDiscard } => true,
        IrCall call => call.Arguments.Any(static argument => argument.Value is IrDiscard),
        _ => false
    };

    // Whether a call, an operator macro or a creation below the node may write memory, so that a missing write of
    // memory cannot be put down to the discard or the initializer
    private static bool WritesMemoryBelow(IrNode node, Compilation compilation) =>
        IrNodeChildren.Exists(node, child => child switch
        {
            IrCall call => call.Classification.Effect == DeviceFunctionEffect.Memory,
            IrUnary { Operator.Method: not null } or IrBinary { Operator.Method: not null } => true,
            IrStructCreation creation => creation.Type.IsSharedMemoryType() ||
                                         (creation.Constructor is { } constructor &&
                                          DeviceFunctionEffects.Classify(constructor, compilation) ==
                                          DeviceFunctionEffect.Memory),
            IrPropertyReference => true,
            _ => false
        });
}
