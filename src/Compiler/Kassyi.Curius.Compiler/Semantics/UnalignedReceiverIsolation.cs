using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Whether a member called on an aligned copy of its receiver (<see cref="UnalignedReceiver"/>) gives what C# gives on
/// the receiver itself: the callee can reach no memory of the receiver except through <c>this</c>. Curius device code has
/// no mutable static state (CURI0065), so the callee reaches memory only through its arguments and the fields of its
/// receiver; this decides from the call site alone and answers "isolated" only when it can prove it.
/// </summary>
/// <remarks>
/// <para>
/// Memory is told apart by where it lives, never by type: .NET lays any memory over any other (<c>Unsafe.As</c>,
/// <c>MemoryMarshal.Cast</c>, an explicit layout), so an <c>int[]</c> may share bytes with an array of structs, as
/// <see cref="InParameterAliasing.MayOverlap"/> assumes. What is certain: a local of the calling method (or a by-value
/// parameter) is reached only by a reference that names it; an array never points at a local; a temporary is reached
/// by nothing else.
/// </para>
/// <para>
/// Not isolated: a <c>ref</c> / <c>in</c> / <c>out</c> argument that may name the receiver's storage; an argument or
/// receiver field that holds a reference (an array, a span, a pointer, ...) unless the receiver is a local and every
/// such reference is an array.
/// </para>
/// </remarks>
internal static class UnalignedReceiverIsolation
{
    /// <summary>Where the receiver's memory lives, for the question whether another reference may reach it.</summary>
    private enum StorageKind : byte
    {
        /// <summary>A value with no storage anyone else names (the result of a call, a conversion).</summary>
        Temporary,

        /// <summary>A local or a by-value parameter of the calling method: <see cref="Storage.Symbol"/>.</summary>
        Local,

        /// <summary>
        /// An array element, a <c>ref</c> / <c>in</c> / <c>out</c> parameter or <c>this</c>: memory of the caller's caller
        /// or the heap, which no local of the calling method is.
        /// </summary>
        OutsideTheMethod,

        /// <summary>Anything else (a <c>ref</c> local, a pointer, a hoisted local): may be any memory.</summary>
        Unknown,
    }

    /// <summary>What a value of a type can reach through the references it holds.</summary>
    private enum Reach : byte
    {
        None,

        /// <summary>Only arrays, which never point at a local.</summary>
        Arrays,

        Anything,
    }

    private readonly record struct Storage(StorageKind Kind, ISymbol? Symbol);

    /// <summary>
    /// Whether <paramref name="callee"/> called with <paramref name="arguments"/> on a copy of
    /// <paramref name="receiver"/> (the aligned struct around it is <paramref name="path"/>) cannot tell the copy from the
    /// receiver.
    /// </summary>
    public static bool IsCallIsolated(ExpressionSyntax receiver, in UnalignedMemberPath path, IMethodSymbol callee,
        SeparatedSyntaxList<ArgumentSyntax> arguments, SemanticModel model)
    {
        var storage = RootOf(path, model);
        if (!IsReceiverIsolated(receiver, storage, model) || MayCommunicate(storage, callee, model))
        {
            return false;
        }

        // [WHY] A reduced extension call passes the static method, whose first parameter is the receiver: the arguments
        // bind from the second
        var skipped = callee is { IsExtensionMethod: true, ReducedFrom: null } ? 1 : 0;
        for (var i = 0; i < arguments.Count; i++)
        {
            var parameter = skipped == 0 || arguments[i].NameColon is not null
                ? callee.FindParameter(arguments, i)
                : ParameterAt(callee, i + skipped);
            // [WHY] Roslyn gives x! no operation of its own, only x
            var argument = model.GetSafeOperation(arguments[i].Expression.UnwrapParenthesesAndNullForgiving());
            if (parameter is null ||
                (parameter.RefKind != RefKind.None && argument.IsVariable() && !AreDisjoint(storage, RootOf(argument))) ||
                !IsUnreachable(storage, ReachOf(parameter.Type)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether a getter or setter of <paramref name="property"/> called on a copy of <paramref name="receiver"/> cannot
    /// tell the copy from the receiver (the value a setter takes included).
    /// </summary>
    public static bool IsAccessorIsolated(ExpressionSyntax receiver, in UnalignedMemberPath path,
        IPropertySymbol property, SemanticModel model)
    {
        var storage = RootOf(path, model);
        return IsReceiverIsolated(receiver, storage, model) && IsUnreachable(storage, ReachOf(property.Type)) &&
               !MayCommunicate(storage, property.GetMethod, model) && !MayCommunicate(storage, property.SetMethod, model);
    }

    // [WHY] Whether an accessor or member called on a copy of memory that other threads see may exchange data with
    // them through it (an atomic on a field, a fence between two field writes, a barrier between a write and a read of
    // another thread's write): the copy would hide the exchange. A local of the calling thread is seen by no other
    private static bool MayCommunicate(Storage storage, IMethodSymbol? callee, SemanticModel model) =>
        callee is not null && storage.Kind is not (StorageKind.Temporary or StorageKind.Local) &&
        SuspensionAnalysis.ReachesCommunication(callee, model.Compilation);

    // The parameter that the unnamed argument at index binds: the params parameter past the end
    private static IParameterSymbol? ParameterAt(IMethodSymbol callee, int index)
    {
        var parameters = callee.Parameters;
        if (index < parameters.Length)
        {
            return parameters[index];
        }

        return parameters.Length > 0 && parameters[parameters.Length - 1].IsParams
            ? parameters[parameters.Length - 1]
            : null;
    }

    // The fields of the receiver are copied with it: a reference among them reaches what it reached before
    private static bool IsReceiverIsolated(ExpressionSyntax receiver, Storage storage, SemanticModel model) =>
        model.GetTypeSymbol(receiver) is { } type && IsUnreachable(storage, ReachOf(type));

    private static bool IsUnreachable(Storage storage, Reach reach) => reach switch
    {
        Reach.None => true,
        Reach.Arrays => storage.Kind is StorageKind.Temporary or StorageKind.Local,
        _ => storage.Kind == StorageKind.Temporary,
    };

    // Whether no reference to b can be a reference into a
    private static bool AreDisjoint(Storage a, Storage b) => (a.Kind, b.Kind) switch
    {
        (StorageKind.Temporary, _) or (_, StorageKind.Temporary) => true,
        (StorageKind.Local, StorageKind.Local) => !SymbolEqualityComparer.Default.Equals(a.Symbol, b.Symbol),
        (StorageKind.Local, StorageKind.OutsideTheMethod) or (StorageKind.OutsideTheMethod, StorageKind.Local) => true,
        _ => false,
    };

    // The storage of the aligned struct around the receiver: this when the path has no base
    private static Storage RootOf(in UnalignedMemberPath path, SemanticModel model) =>
        path.Base switch
        {
            null => new Storage(StorageKind.OutsideTheMethod, null),
            { } holder when ConditionalReceiverValue.Is(holder) => new Storage(StorageKind.Temporary, null),
            { } holder => RootOf(model.GetSafeOperation(holder))
        };

    // The storage that a variable (or value) of a chain of struct fields lives in
    private static Storage RootOf(IOperation? operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IParenthesizedOperation parenthesized:
                    operation = parenthesized.Operand;
                    continue;
                // [WHY] A ref field refers to storage of its own (ref d[0].Inner), not to its holder's: it is no link
                case IFieldReferenceOperation
                {
                    Field: { IsStatic: false, RefKind: RefKind.None }, Instance: { Type.IsValueType: true } instance
                }:
                    operation = instance;
                    continue;
                case IInlineArrayAccessOperation inlineArray:
                    operation = inlineArray.Instance;
                    continue;
                case ILocalReferenceOperation { Local: { RefKind: RefKind.None } local }:
                    return new Storage(StorageKind.Local, local);
                case IParameterReferenceOperation { Parameter: { RefKind: RefKind.None } parameter }:
                    return new Storage(StorageKind.Local, parameter);
                case IParameterReferenceOperation or IInstanceReferenceOperation or IArrayElementReferenceOperation:
                    return new Storage(StorageKind.OutsideTheMethod, null);
                default:
                    return operation is not null && !operation.IsVariable()
                        ? new Storage(StorageKind.Temporary, null)
                        : new Storage(StorageKind.Unknown, null);
            }
        }
    }

    private static Reach ReachOf(ITypeSymbol type) =>
        ReachOf(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));

    private static Reach ReachOf(ITypeSymbol type, HashSet<ITypeSymbol> entered)
    {
        var unwrapped = type.UnwrapNullable();
        if (unwrapped is IArrayTypeSymbol array)
        {
            return Max(Reach.Arrays, ReachOf(array.ElementType, entered));
        }

        // [WHY] An IntPtr / UIntPtr may hold an address
        if (unwrapped.SpecialType is not SpecialType.None || unwrapped.TypeKind == TypeKind.Enum)
        {
            return unwrapped.IsReferenceType ||
                   unwrapped.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr
                ? Reach.Anything
                : Reach.None;
        }

        if (unwrapped is not INamedTypeSymbol { TypeKind: TypeKind.Struct, IsRefLikeType: false } named)
        {
            return Reach.Anything;
        }

        if (!entered.Add(named))
        {
            return Reach.None;
        }

        var reach = Reach.None;
        foreach (var member in named.GetMembers())
        {
            var held = member switch
            {
                // [WHY] A fixed-size buffer is typed as a pointer but holds its elements in place
                IFieldSymbol { IsStatic: false, IsFixedSizeBuffer: false } field => field.Type,
                IPropertySymbol { IsStatic: false, IsIndexer: false } property when StructAbiMembers.IsAutoProperty(property) =>
                    property.Type,
                _ => null,
            };
            if (held is null)
            {
                continue;
            }

            reach = Max(reach, ReachOf(held, entered));
            if (reach == Reach.Anything)
            {
                break;
            }
        }

        return reach;
    }

    private static Reach Max(Reach a, Reach b) => a > b ? a : b;
}
