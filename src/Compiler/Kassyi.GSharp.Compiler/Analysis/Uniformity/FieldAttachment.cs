using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using static Kassyi.GSharp.Compiler.Analysis.MemoryOperations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Whether every field of a struct a method uses keeps referring to the memory the summary keys it by, so that its
/// summary may keep each field apart (<see cref="CalleeVariance.RepointsFields"/> clear).
/// </summary>
/// <remarks>
/// A memory value is an array, span, <c>SharedMemory&lt;T&gt;</c>, pointer or type parameter (bare memory), or a struct
/// or tuple that holds one in a field. The memory a field names is keyed by the field, so the keys hold only while no
/// bare memory moves into a field the analysis does not merge with it. This is a whitelist: each memory value of the
/// method (its operations, and those of the lambdas and local functions spliced into it) must be used in one of these
/// ways, or the method detaches its fields:
/// <list type="bullet">
/// <item><description>
/// the array, span or pointer of an element, the instance of a field or property (whose accessors, unless readonly or
/// auto-implemented, count as callees), or an operand of a comparison;
/// </description></item>
/// <item><description>
/// a conversion that keeps it bare memory (an array to a span), or a struct that holds memory;
/// </description></item>
/// <item><description>
/// assigned to a local (which <see cref="MemoryRecording.Hold"/> follows), a value of a type parameter into an element,
/// or a struct into another local;
/// </description></item>
/// <item><description>
/// bare memory assigned to a field of a struct the method holds or a <c>ref</c> parameter reaches
/// (<see cref="Aliases"/>, which the summary merges);
/// </description></item>
/// <item><description>
/// an argument or receiver of a local function (spliced here), of a function whose own summary keeps its fields
/// attached, or of a function without a body that cannot store memory into a variable of the caller (it takes memory
/// only by value as an array, span or <c>SharedMemory&lt;T&gt;</c> of elements without memory, may not write a
/// receiver that holds memory, and returns no struct that holds memory); any other callee (a recursion cycle, a
/// primary constructor, an interface member) detaches them;
/// </description></item>
/// <item><description>
/// returned by the method (a caller follows bare memory a call returns to the memory of its arguments, and to each
/// field of a struct argument: MemoryResolver).
/// </description></item>
/// </list>
/// Anything else (bare memory stored into a property, a field of another struct, a <c>ref</c> local or a tuple, or
/// converted to another type) detaches them. A struct that holds memory returned or stored beyond a local, here or in
/// a callee, detaches them only when the method also aliases a field.
/// </remarks>
internal sealed class FieldAttachment
{
    // Whether a struct type holds memory in a field, by type; a construction met again on the way down is searched once
    private readonly Dictionary<ITypeSymbol, bool> _holdsMemory = new(SymbolEqualityComparer.Default);

    private readonly HashSet<ITypeSymbol> _path = new(SymbolEqualityComparer.Default);

    // The functions that receive a memory value of the method, whose summaries decide (Detaches)
    private readonly HashSet<IMethodSymbol> _callees = new(SymbolEqualityComparer.Default);

    // The flow captures that hold a struct made here (the receiver of an object initializer or a with expression)
    private readonly HashSet<CaptureId> _madeHere = [];

    private bool _detached;

    // Whether a struct that holds memory moves into a variable a caller reaches (returned, or stored beyond a local)
    private bool _storesStructs;

    // The calls that take a struct that holds memory by ref or out (or as the receiver of a member that may write
    // it), with where the struct is and its type: a callee that makes a field of it refer to other memory
    // (CalleeVariance.FieldAliases) does that to this struct
    private readonly List<(IMethodSymbol Callee, AliasRoot Root, ITypeSymbol Type)> _refCalls = [];

    // The calls that return a struct that holds memory, with its type: a callee that does not keep its fields apart
    // may return one whose fields refer to each other's memory, wherever the method then puts it
    private readonly List<(IMethodSymbol Callee, ITypeSymbol Type)> _returnCalls = [];

    // The calls that take bare memory in a field of a struct by ref or out (Replace(ref p.First, p.Second)), with the
    // type of that struct: a callee that does not keep its fields apart may make the field refer to another field
    private readonly List<(IMethodSymbol Callee, ITypeSymbol Type)> _fieldRefCalls = [];

    /// <summary>
    /// The structs that hold memory passed by ref or out or as a receiver, whose fields a callee may alias.
    /// </summary>
    public List<ITypeSymbol> RefArgumentTypes { get; } = [];

    /// <summary>
    /// The assignments of bare memory into a field of a struct that only the method holds (a local, a by-value
    /// parameter, a struct made here) or that a <c>ref</c> or <c>out</c> parameter reaches (<c>Exported</c>): the
    /// field then refers to the memory of the value, which the summary merges (MemoryUniformity.Summarize) unless a
    /// struct it holds leaves the method (<see cref="Check"/>), and passes on to the caller when exported.
    /// </summary>
    public List<(ISimpleAssignmentOperation Assignment, bool Exported)> Aliases { get; } = [];

    /// <summary>Checks each memory value of a top-level operation of the method.</summary>
    // Every operation is checked, also once the fields detach, so that Aliases and the ref calls are complete for the
    // flow (AddFlowAliases)
    public void AddTopOperation(IOperation operation)
    {
        foreach (var descendant in operation.DescendantsAndSelf())
        {
            if (descendant is IFlowCaptureOperation
                {
                    Value: IObjectCreationOperation or IWithOperation or IDefaultValueOperation
                } capture)
            {
                _madeHere.Add(capture.Id);
            }

            AddReturnCall(descendant);
            if (!IsKept(descendant))
            {
                _detached = true;
            }
        }
    }

    /// <summary>
    /// Whether a field may refer to the memory of another field where the method returns: it uses a memory value
    /// outside the whitelist, passes one to a function that may, or makes a field of a struct it holds refer to other
    /// memory (<see cref="Aliases"/>) while a struct leaves it. And whether a struct that holds memory may move into a
    /// variable its caller reaches, in it or in a callee (<see cref="CalleeVariance.StoresStructs"/>). And the aliases
    /// that callees make in structs the method passes them by ref: those of a struct it holds (<c>Held</c>) and those
    /// of a struct a ref or out parameter reaches (<c>Exported</c>).
    /// </summary>
    public FieldCheck Check(UniformityValueReader reader)
    {
        var storesStructs = _storesStructs;
        var held = ImmutableArray.CreateBuilder<FieldAlias>();
        var exported = ImmutableArray.CreateBuilder<FieldAlias>();
        if (CalleesDetach(reader, ref storesStructs) || RefCallsDetach(reader, held, exported))
        {
            return new FieldCheck(true, true, [], []);
        }

        var hasAliases = Aliases.Count > 0 || held.Count > 0 || exported.Count > 0;
        return new FieldCheck(_detached || (storesStructs && hasAliases), storesStructs, held.ToImmutable(),
            exported.ToImmutable());
    }

    /// <summary>
    /// The aliases that hold in the flow of the method, from its start: those its callees make in the structs it
    /// passes them by ref or as a receiver (<see cref="CalleeVariance.FieldAliases"/>), and the struct types whose
    /// fields all may alias, as a callee that does not keep its fields apart takes one of them (also as the receiver
    /// of an accessor, or a field of one by ref) or returns one.
    /// </summary>
    public void AddFlowAliases(UniformityValueReader reader, List<FieldAlias> aliases, List<ITypeSymbol> structs)
    {
        foreach (var (method, _, type) in _refCalls)
        {
            if (TryGetAttachedSummary(reader, method, out var summary))
            {
                if (!summary.FieldAliases.IsDefaultOrEmpty)
                {
                    aliases.AddRange(summary.FieldAliases);
                }
            }
            else
            {
                structs.Add(type);
            }
        }

        // A function without a body (a StackLinq stage, a member of Span<T>) returns a library struct whose fields the
        // method does not name; one with a body whose summary does not keep its fields apart may return the struct
        // with a field repointed
        foreach (var (method, type) in _returnCalls)
        {
            if (reader.TryGetSummarizedCallee(method, out _, out _) && !TryGetAttachedSummary(reader, method, out _))
            {
                structs.Add(type);
            }
        }

        foreach (var (method, type) in _fieldRefCalls)
        {
            if (!TryGetAttachedSummary(reader, method, out _))
            {
                structs.Add(type);
            }
        }
    }

    // Whether a callee may detach the fields: a primary constructor, a function without a body that may store memory,
    // or one whose summary detaches them (or is not known yet, a recursion cycle)
    private bool CalleesDetach(UniformityValueReader reader, ref bool storesStructs)
    {
        foreach (var method in _callees)
        {
            if (method.IsPrimaryConstructor())
            {
                return true;
            }

            if (!reader.TryGetSummarizedCallee(method, out var callee, out var declaration))
            {
                if (IsPassThrough(method))
                {
                    continue;
                }

                return true;
            }

            var summary = reader.GetCalleeSummary(callee, declaration, default);
            if (summary.MemoryAtExit.IsDefault || summary.RepointsFields)
            {
                return true;
            }

            storesStructs |= summary.StoresStructs;
        }

        return false;
    }

    // The aliases callees make in the structs passed them by ref: kept for a struct the method holds, passed on for one
    // a ref parameter reaches; a struct elsewhere detaches the fields
    private bool RefCallsDetach(UniformityValueReader reader, ImmutableArray<FieldAlias>.Builder held,
        ImmutableArray<FieldAlias>.Builder exported)
    {
        foreach (var (method, root, _) in _refCalls)
        {
            if (!TryGetAttachedSummary(reader, method, out var summary) || summary.FieldAliases.IsDefaultOrEmpty)
            {
                continue;
            }

            switch (root)
            {
                case AliasRoot.Held:
                    AddDistinct(held, summary.FieldAliases);
                    break;
                case AliasRoot.RefParameter:
                    AddDistinct(exported, summary.FieldAliases);
                    break;
                default:
                    return true;
            }
        }

        return false;
    }

    private static void AddDistinct(ImmutableArray<FieldAlias>.Builder aliases, ImmutableArray<FieldAlias> added)
    {
        foreach (var alias in added)
        {
            if (!aliases.Contains(alias))
            {
                aliases.Add(alias);
            }
        }
    }

    // The summary of a callee with a body that keeps its fields apart
    private static bool TryGetAttachedSummary(UniformityValueReader reader, IMethodSymbol method,
        out CalleeVariance summary)
    {
        summary = default;
        if (!reader.TryGetSummarizedCallee(method, out var callee, out var declaration))
        {
            return false;
        }

        summary = reader.GetCalleeSummary(callee, declaration, default);
        return !summary.MemoryAtExit.IsDefault && !summary.RepointsFields;
    }

    private bool IsKept(IOperation operation)
    {
        var type = operation.Type;
        if (operation is IAssignmentOperation || !HoldsMemory(type))
        {
            return true;
        }

        var bare = IsBare(type);
        return operation.Parent switch
        {
            // A top-level operation: a discarded value, or the value the method returns
            null => bare || StoresStruct(),
            IArrayElementReferenceOperation element => element.ArrayReference == operation,
            IPropertyReferenceOperation property => property.Instance == operation &&
                (IsMemoryType(type) || type is IPointerTypeSymbol || KeepAccessors(property)),
            IFieldReferenceOperation field => field.Instance == operation,
            IBinaryOperation { OperatorMethod: { } binaryOperator } => KeepCallee(binaryOperator),
            IUnaryOperation { OperatorMethod: { } unaryOperator } => KeepCallee(unaryOperator),
            IIncrementOrDecrementOperation { OperatorMethod: { } increment } => KeepCallee(increment),
            IConversionOperation { OperatorMethod: { } conversionOperator } => KeepCallee(conversionOperator),
            ICompoundAssignmentOperation { OperatorMethod: { } compoundOperator } compound =>
                KeepCallee(compoundOperator) && KeepAssigned(compound, operation, type, bare),
            IFlowCaptureOperation or IBinaryOperation or IIsNullOperation or IIsPatternOperation => true,
            IConversionOperation conversion => HoldsMemory(conversion.Type) && IsBare(conversion.Type) == bare,
            ISimpleAssignmentOperation { IsRef: true } => false,
            IAssignmentOperation assignment => KeepAssigned(assignment, operation, type, bare),
            IArgumentOperation { Parent: IInvocationOperation invocation } argument =>
                KeepCallee(invocation.TargetMethod) && AddRefCall(argument, invocation.TargetMethod, bare),
            IArgumentOperation { Parent: IObjectCreationOperation { Constructor: { } constructor } } argument =>
                KeepCallee(constructor) && AddRefCall(argument, constructor, bare),
            IInvocationOperation invocation => invocation.Instance == operation &&
                KeepCallee(invocation.TargetMethod) && AddReceiverCall(operation, invocation.TargetMethod, bare),
            { Kind: OperationKind.None } pointed => IsPointerLocation(pointed),
            _ => false
        };
    }

    // The target or the value of an assignment: a struct may be assigned to any target (it leaves the method unless
    // the target is a local); bare memory to a local, a value of a type parameter to an element, or bare memory to a
    // field of a held struct (an alias)
    private bool KeepAssigned(IAssignmentOperation assignment, IOperation operation, ITypeSymbol? type, bool bare)
    {
        if (assignment.Target == operation)
        {
            return !bare || IsPlainLocal(operation) || (IsElement(operation) && type is ITypeParameterSymbol) ||
                AddAlias(assignment);
        }

        if (!bare)
        {
            return IsPlainLocal(assignment.Target) || StoresStruct();
        }

        return IsPlainLocal(assignment.Target) || (IsElement(assignment.Target) && type is ITypeParameterSymbol) ||
            IsHeldField(assignment);
    }

    private bool StoresStruct()
    {
        _storesStructs = true;
        return true;
    }

    // A struct that holds memory passed by ref or out: the callee may make its fields refer to other memory
    // (or bare memory in a field of such a struct, which the callee may make refer to the memory of another field)
    private bool AddRefCall(IArgumentOperation argument, IMethodSymbol callee, bool bare)
    {
        if (argument.Parameter is not { RefKind: RefKind.Ref or RefKind.Out } ||
            callee.MethodKind == MethodKind.LocalFunction)
        {
            return true;
        }

        if (!bare)
        {
            AddRefCall(callee, argument.Value);
        }
        else if (Unwrap(argument.Value) is IMemberReferenceOperation { Instance.Type: { IsValueType: true } type })
        {
            _fieldRefCalls.Add((callee, type));
        }

        return true;
    }

    // A struct that holds memory as the receiver of a member that may write it
    private bool AddReceiverCall(IOperation receiver, IMethodSymbol callee, bool bare)
    {
        if (!bare && !callee.IsStatic && !callee.IsReadOnly && callee.MethodKind != MethodKind.LocalFunction)
        {
            AddRefCall(callee, receiver);
        }

        return true;
    }

    // A struct that holds memory returned by a function (a method, a getter that is not auto-implemented, a
    // user-defined operator or conversion); a local function is spliced into the method and checked here
    private void AddReturnCall(IOperation operation)
    {
        if (operation.Type is not { IsValueType: true } type || !HoldsMemory(type) || IsBare(type))
        {
            return;
        }

        var callee = operation switch
        {
            IInvocationOperation invocation => invocation.TargetMethod,
            IPropertyReferenceOperation { Property.GetMethod: { } getter } property
                when !StructAbiMembers.IsAutoProperty(property.Property) &&
                     !(property.Parent is ISimpleAssignmentOperation simple && simple.Target == property) => getter,
            IBinaryOperation { OperatorMethod: { } binaryOperator } => binaryOperator,
            IUnaryOperation { OperatorMethod: { } unaryOperator } => unaryOperator,
            IConversionOperation { OperatorMethod: { } conversionOperator } => conversionOperator,
            _ => null
        };
        if (callee is { MethodKind: not MethodKind.LocalFunction })
        {
            _returnCalls.Add((callee, type));
        }
    }

    private void AddAccessorCall(IOperation? instance, IMethodSymbol accessor)
    {
        if (instance is not null)
        {
            AddReceiverCall(instance, accessor, IsBare(instance.Type));
        }
    }

    private void AddRefCall(IMethodSymbol callee, IOperation value)
    {
        if (value.Type is { } type)
        {
            _refCalls.Add((callee, GetRoot(value), type));
            RefArgumentTypes.Add(type);
        }
    }

    // Bare memory assigned to a field of a struct the method holds or a ref parameter reaches: kept, as the summary
    // merges the field with the memory of the value (and passes it on for a ref parameter)
    private bool AddAlias(IAssignmentOperation assignment)
    {
        var root = GetAliasRoot(assignment);
        if (root == AliasRoot.None)
        {
            return false;
        }

        Aliases.Add(((ISimpleAssignmentOperation)assignment, root == AliasRoot.RefParameter));
        return true;
    }

    private bool IsHeldField(IAssignmentOperation assignment) => GetAliasRoot(assignment) != AliasRoot.None;

    // A plain assignment to a field (or an auto-property, a key of the summary) of a struct, and where that struct is
    private AliasRoot GetAliasRoot(IAssignmentOperation assignment)
    {
        var target = Unwrap(assignment.Target);
        return assignment is ISimpleAssignmentOperation { IsRef: false } &&
            target is IFieldReferenceOperation or IPropertyReferenceOperation { Property.IsIndexer: false } &&
            GetName(target) is { } name && MemoryValues.TryGetFieldKey(name, out _) &&
            target is IMemberReferenceOperation { Instance: { } instance }
                ? GetRoot(instance)
                : AliasRoot.None;
    }

    // Where a struct is, through fields of structs: a local, a by-value parameter or a struct made here (Held), a ref
    // or out parameter (RefParameter), or somewhere else (None)
    private AliasRoot GetRoot(IOperation reference)
    {
        var root = Unwrap(reference);
        while (true)
        {
            if (root.Type is not { IsValueType: true })
            {
                return AliasRoot.None;
            }

            if (root is not IFieldReferenceOperation { Instance: { } instance })
            {
                break;
            }

            root = Unwrap(instance);
        }

        return root switch
        {
            ILocalReferenceOperation { Local.IsRef: false } => AliasRoot.Held,
            IParameterReferenceOperation { Parameter.RefKind: RefKind.None } => AliasRoot.Held,
            IParameterReferenceOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } => AliasRoot.RefParameter,
            IFlowCaptureReferenceOperation capture when _madeHere.Contains(capture.Id) => AliasRoot.Held,
            _ => AliasRoot.None
        };
    }

    // A local function is spliced into the method, so its body is checked here; any other callee by its summary
    private bool KeepCallee(IMethodSymbol method)
    {
        if (method.MethodKind != MethodKind.LocalFunction)
        {
            _callees.Add(method);
        }

        return true;
    }

    // The accessor a property read or written on a struct (or a value of a type parameter) runs is a callee, as a
    // setter or a getter that is not readonly may repoint the fields of the receiver; an auto-property only reads or
    // writes its backing field. A plain assignment runs the setter only, a compound one, an increment or a
    // deconstruction both
    private bool KeepAccessors(IPropertyReferenceOperation reference)
    {
        var property = reference.Property;
        if (StructAbiMembers.IsAutoProperty(property))
        {
            return true;
        }

        var assigned = reference.Parent is ISimpleAssignmentOperation simple && simple.Target == reference;
        var written = reference.Parent is IAssignmentOperation assignment && assignment.Target == reference ||
            reference.Parent is IIncrementOrDecrementOperation or ITupleOperation;
        // A readonly getter cannot repoint the receiver, but the struct that holds memory it returns may refer to
        // other memory (a copy with its fields swapped)
        // An accessor that may write the receiver is a call on it, whose aliases hold in the flow (AddFlowAliases)
        var instance = reference.Instance;
        if (!assigned && property.GetMethod is { } getter &&
            (!getter.IsReadOnly || (HoldsMemory(property.Type) && !IsBare(property.Type))))
        {
            _callees.Add(getter);
            AddAccessorCall(instance, getter);
        }

        if (written && property.SetMethod is { IsReadOnly: false } setter)
        {
            _callees.Add(setter);
            AddAccessorCall(instance, setter);
        }

        return true;
    }

    // A function without a body to analyze (Gpu.NotNull, a constructor or member of Span<T>) keeps the fields attached
    // when it cannot store memory into a variable of the caller: no receiver it may write that holds memory, memory
    // taken only by value as an array, span or SharedMemory<T> of elements without memory (a returned one refers to
    // the memory of its arguments, MemoryRecording.Hold), and no struct or reference that holds memory returned
    private bool IsPassThrough(IMethodSymbol method)
    {
        var receiverKept = method.IsStatic || method.MethodKind == MethodKind.Constructor ||
            (method.ReducedFrom is { } extension
                ? IsValueKept(extension.Parameters[0].RefKind, method.ReceiverType)
                : method.ContainingType is { IsValueType: true, TypeKind: not TypeKind.Interface } type &&
                  (method.IsReadOnly || !HoldsMemory(type)));
        if (!receiverKept || !IsValueKept(RefKind.None, method.ReturnType) ||
            (method.RefKind != RefKind.None && HoldsMemory(method.ReturnType)))
        {
            return false;
        }

        foreach (var parameter in method.Parameters)
        {
            if (!IsValueKept(parameter.RefKind, parameter.Type))
            {
                return false;
            }
        }

        return true;
    }

    // A value of type passed with refKind that cannot carry memory into a variable of the caller
    private bool IsValueKept(RefKind refKind, ITypeSymbol? type)
    {
        if (!HoldsMemory(type))
        {
            return true;
        }

        if (refKind is not (RefKind.None or RefKind.In or RefKind.RefReadOnlyParameter))
        {
            return false;
        }

        var element = type switch
        {
            IArrayTypeSymbol array => array.ElementType,
            INamedTypeSymbol { TypeArguments: [var argument] } named when IsMemoryType(named) => argument,
            _ => null
        };
        return element is not null && !HoldsMemory(element);
    }

    private static bool IsPlainLocal(IOperation operation) =>
        Unwrap(operation) is ILocalReferenceOperation { Local.IsRef: false };

    private static bool IsElement(IOperation operation) =>
        Unwrap(operation) is IArrayElementReferenceOperation or
            IPropertyReferenceOperation { Property.IsIndexer: true };

    // Bare memory: an array, span, SharedMemory<T>, pointer, or a type parameter that may be one (an unmanaged one
    // holds no managed array)
    private static bool IsBare(ITypeSymbol? type) =>
        IsMemoryType(type) || type is IPointerTypeSymbol ||
        type is ITypeParameterSymbol { HasUnmanagedTypeConstraint: false };

    private bool HoldsMemory(ITypeSymbol? type)
    {
        if (IsBare(type))
        {
            return true;
        }

        if (type is not INamedTypeSymbol { IsValueType: true, SpecialType: SpecialType.None, TypeKind: TypeKind.Struct }
            named)
        {
            return false;
        }

        if (_holdsMemory.TryGetValue(named, out var holds))
        {
            return holds;
        }

        if (GrowingGenericStructs.IsLargerConstruction(named, _path) || !_path.Add(named))
        {
            return false;
        }

        foreach (var member in named.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field && HoldsMemory(field.Type))
            {
                holds = true;
                break;
            }
        }

        _path.Remove(named);
        _holdsMemory[named] = holds;
        return holds;
    }
}

/// <summary>Where a struct whose field an alias assigns is (<see cref="FieldAttachment"/>).</summary>
internal enum AliasRoot
{
    None,
    Held,
    RefParameter
}

/// <summary>
/// What <see cref="FieldAttachment.Check"/> finds: whether the fields detach, whether a struct leaves the method, and
/// the aliases callees make in the structs it passes them by ref.
/// </summary>
internal readonly record struct FieldCheck(
    bool Detaches,
    bool StoresStructs,
    ImmutableArray<FieldAlias> Held,
    ImmutableArray<FieldAlias> Exported);
