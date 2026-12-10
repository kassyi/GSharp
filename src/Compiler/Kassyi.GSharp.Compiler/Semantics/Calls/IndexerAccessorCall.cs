using Kassyi.GSharp.Compiler.Instantiation;
using Kassyi.GSharp.Compiler.Layout;
using Kassyi.GSharp.Compiler.Marshaling;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Turns a read or an assignment of an indexer of a struct that G# emits into a call of its accessor function:
/// <c>s[1]</c> becomes <c>s.__gsharp_mb_get_Item(1)</c> and <c>s[1] = v;</c> becomes <c>s.__gsharp_mb_set_Item(1, v)</c>.
/// </summary>
/// <remarks>
/// [WHY] C++ has no <c>operator[]</c> on the emitted struct, and a name for each accessor keeps two indexers whose
/// accessors take the same C++ parameter types apart (<c>this[int] { set; }</c> and <c>this[int, int] { get; }</c>
/// both take <c>(int, int)</c> as functions of one name). Indexers of the same accessor name are told apart by the order
/// of their declaration (<c>_o0</c>, <c>_o1</c>), never by C++ overload resolution: the call that C# bound is the call
/// that runs. A property is <see cref="PropertyAccessorCall"/>.
/// </remarks>
internal static class IndexerAccessorCall
{
    /// <summary>
    /// Whether <paramref name="symbol"/> is an indexer of a struct that <paramref name="dialect"/> writes under its
    /// encoded name, whether or not G# can write its accessors (<see cref="HasAccessorFunctions"/>).
    /// </summary>
    public static bool IsStructIndexer(ISymbol? symbol, ITranspilerDialect dialect) =>
        symbol is IPropertySymbol { IsIndexer: true, IsStatic: false, ContainingType: { TypeKind: TypeKind.Struct } type } &&
        !type.HasAttribute(KnownAttributes.InlineArray) &&
        EmittedUserTypes.IsEncodedUserType(type, dialect);

    /// <summary>
    /// Whether the accessors of <paramref name="indexer"/> are emitted as member functions of its struct: a value
    /// indexer that the struct names (not an explicit interface implementation, which only a call through the interface
    /// reaches) and that has no <c>params</c>, by-reference or reference type parameter or result, and no parameter or
    /// result of a value type the device has no representation for (<c>decimal</c>, <c>DateTime</c>). An indexer that G#
    /// does not write is reported at its uses (<see cref="GetUnsupportedReason"/>), and its definition is not written,
    /// so a struct with such an indexer that the kernel never calls still compiles.
    /// </summary>
    public static bool HasAccessorFunctions(IPropertySymbol indexer) =>
        indexer is { IsIndexer: true, IsStatic: false, IsImplicitlyDeclared: false, RefKind: RefKind.None } &&
        indexer.ExplicitInterfaceImplementations.IsEmpty &&
        GetUnsupportedReason(indexer) == null;

    /// <summary>
    /// Whether <paramref name="property"/> is an indexer whose accessors an emitted user struct writes as member
    /// functions (<see cref="HasAccessorFunctions"/>): the indexers that the effect analysis follows into their
    /// bodies, as it does for a computed property.
    /// </summary>
    public static bool IsEmittedStructIndexer(IPropertySymbol property) =>
        property.ContainingType is { } type && EmittedUserTypes.IsEmittedUserType(type) &&
        HasAccessorFunctions(property);

    /// <summary>
    /// The GSH0003 text for the use of <paramref name="indexer"/> that G# does not write, or <see langword="null"/>
    /// when it writes it.
    /// </summary>
    public static string? GetUnsupportedReason(IPropertySymbol indexer)
    {
        if (indexer.RefKind != RefKind.None)
        {
            return GpuCodeConstraints.RefReturningIndexer;
        }

        foreach (var parameter in indexer.Parameters)
        {
            if (parameter.IsParams)
            {
                return GpuCodeConstraints.ParamsIndexer;
            }

            if (parameter.RefKind != RefKind.None)
            {
                return GpuCodeConstraints.ByReferenceIndexerParameter;
            }

            if (GetUnsupportedTypeReason(parameter.Type) is { } parameterReason)
            {
                return parameterReason;
            }
        }

        return GetUnsupportedTypeReason(indexer.Type);
    }

    // The reason a device function cannot take or return a value of the type, or null when it can
    private static string? GetUnsupportedTypeReason(ITypeSymbol type)
    {
        if (IsManagedReferenceType(type))
        {
            return GpuCodeConstraints.ReferenceTypeIndexer;
        }

        // [WHY] The definition of an accessor is written whether or not the kernel calls it, so a parameter of a type
        // the device has no name for (decimal, DateTime) would fail the C++ build of a struct that only declares the
        // indexer. The numeric types never reach the type map.
        return BuiltinNumerics.IsBuiltinNumeric(type) ||
               (StructLayoutValidator.HasDeviceRepresentation(type, HostDialects.Cuda) &&
                StructLayoutValidator.HasDeviceRepresentation(type, HostDialects.Cpu))
            ? null
            : GpuCodeConstraints.NoDeviceTypeIndexer;
    }

    // string, object, a class, an interface or a delegate: a type a device function cannot take or return (an array
    // and a type parameter are the device's own)
    private static bool IsManagedReferenceType(ITypeSymbol type) =>
        type is { IsReferenceType: true, TypeKind: not (TypeKind.Array or TypeKind.TypeParameter) };

    /// <summary>
    /// The struct type of the copy that <paramref name="access"/> calls the getter of <paramref name="indexer"/> on, or
    /// <see langword="null"/> when it calls on the receiver itself: the getter may change its receiver and C# reads the
    /// receiver as a readonly variable (<see cref="PropertyAccessorCall.PlanCopyType"/> for a property), or as a value
    /// (the result of a conditional expression, an assignment, a call), which C# calls the getter on a temporary of.
    /// </summary>
    /// <remarks>
    /// [WHY] <c>(f ? a : b)[1]</c> is a C++ lvalue of <c>a</c> or <c>b</c> where C# has a value, so a getter that
    /// changes its receiver would write the variable.
    /// </remarks>
    public static INamedTypeSymbol? PlanCopyType(SyntaxNode access, IPropertySymbol indexer, SemanticModel model,
        INamedTypeSymbol? currentStruct) =>
        !PropertyAccessorCall.IsAssignmentTarget(access) &&
        !PropertyAccessorCall.IsConstGetter(indexer, model.Compilation) &&
        model.GetSafeOperation(access) is IPropertyReferenceOperation { Instance: { } receiver } &&
        (ReadOnlyReceivers.IsReadOnlyVariable(receiver) || IsValue(receiver))
            ? PropertyAccessorCall.CopyTypeOf(indexer, currentStruct, model.Compilation)
            : null;

    // Whether the receiver is a value that C# calls the getter on a temporary of, rather than a variable. The value
    // forms are listed and anything else is a variable: a name, an element, this, a ref result, a field of a variable,
    // and the forms Roslyn gives no public operation type (a pointer indirection *p, p->F, p[i]), which are variables
    // in C#. A form missing from the list would call the getter on the variable itself, which is what C++ does for
    // the same receiver, so only the copy of a value needs the list to be complete.
    // A field of a struct is a value only when the struct is: (f ? a : b).Field and an auto property's value .Field
    // are values, as in ReadOnlyReceivers.IsReadOnlyVariable.
    private static bool IsValue(IOperation receiver) =>
        receiver switch
        {
            IParenthesizedOperation parenthesized => IsValue(parenthesized.Operand),
            IFieldReferenceOperation { Instance: { } instance, Field.ContainingType.IsValueType: true } =>
                IsValue(instance),
            IInlineArrayAccessOperation inlineArray => IsValue(inlineArray.Instance),
            IInvocationOperation invocation => invocation.TargetMethod.RefKind == RefKind.None,
            IFunctionPointerInvocationOperation pointerInvocation =>
                pointerInvocation.Target.Type is IFunctionPointerTypeSymbol { Signature.RefKind: RefKind.None },
            IPropertyReferenceOperation reference => reference.Property.RefKind == RefKind.None,
            IConditionalOperation conditional => !conditional.IsRef,
            ISimpleAssignmentOperation simple => !simple.IsRef,
            IAssignmentOperation or IObjectCreationOperation or ITypeParameterObjectCreationOperation or
                IDefaultValueOperation or IWithOperation or IConversionOperation or IUnaryOperation or
                IBinaryOperation or IIncrementOrDecrementOperation or ICoalesceOperation or
                ISwitchExpressionOperation or IConditionalAccessOperation or IConditionalAccessInstanceOperation or
                IAwaitOperation or ILiteralOperation => true,
            _ => false
        };

    /// <summary>
    /// The name of the accessor member function: the metadata name of the accessor (<c>get_Item</c>, or
    /// <c>get_&lt;Name&gt;</c> under <c>[IndexerName]</c>), with the ordinal of the indexer among those of the struct
    /// that have the same accessor name when there are several.
    /// </summary>
    public static string GetAccessorName(IMethodSymbol accessor)
    {
        var ordinal = GetOverloadOrdinal(accessor);
        return ordinal < 0 ? accessor.Name : accessor.Name + "_o" + ordinal;
    }

    // The position of the indexer of the accessor among the indexers of its struct that have an accessor of the same
    // name, in declaration order; -1 when it is the only one
    private static int GetOverloadOrdinal(IMethodSymbol accessor)
    {
        if (accessor.AssociatedSymbol is not IPropertySymbol { ContainingType: { } type } indexer)
        {
            return -1;
        }

        var accessorName = accessor.Name;
        var sameName = 0;
        var position = 0;
        foreach (var member in type.GetMembers())
        {
            if (member is not IPropertySymbol { IsIndexer: true, IsStatic: false } other ||
                (other.GetMethod?.Name != accessorName && other.SetMethod?.Name != accessorName))
            {
                continue;
            }

            if (SymbolEqualityComparer.Default.Equals(other, indexer))
            {
                position = sameName;
            }

            sameName++;
        }

        return sameName > 1 ? position : -1;
    }
}
