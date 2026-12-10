using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using static Kassyi.GSharp.Compiler.Analysis.AttachedCallees;
using static Kassyi.GSharp.Compiler.Analysis.MemoryHoldingTypes;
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
    private readonly MemoryHoldingTypes _types = new();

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
    private readonly ImmutableArray<(IMethodSymbol Callee, AliasRoot Root, ITypeSymbol Type)>.Builder _refCalls =
        ImmutableArray.CreateBuilder<(IMethodSymbol Callee, AliasRoot Root, ITypeSymbol Type)>();

    // The calls that return a struct that holds memory, with its type: a callee that does not keep its fields apart
    // may return one whose fields refer to each other's memory, wherever the method then puts it
    private readonly ImmutableArray<(IMethodSymbol Callee, ITypeSymbol Type)>.Builder _returnCalls =
        ImmutableArray.CreateBuilder<(IMethodSymbol Callee, ITypeSymbol Type)>();

    // The calls that take bare memory in a field of a struct by ref or out (Replace(ref p.First, p.Second)), with the
    // type of that struct: a callee that does not keep its fields apart may make the field refer to another field
    private readonly ImmutableArray<(IMethodSymbol Callee, ITypeSymbol Type)>.Builder _fieldRefCalls =
        ImmutableArray.CreateBuilder<(IMethodSymbol Callee, ITypeSymbol Type)>();

    /// <summary>
    /// The structs that hold memory passed by ref or out or as a receiver, whose fields a callee may alias.
    /// </summary>
    public ImmutableArray<ITypeSymbol>.Builder RefArgumentTypes { get; } = ImmutableArray.CreateBuilder<ITypeSymbol>();

    /// <summary>
    /// The assignments of bare memory into a field of a struct that only the method holds (a local, a by-value
    /// parameter, a struct made here) or that a <c>ref</c> or <c>out</c> parameter reaches (<c>Exported</c>): the
    /// field then refers to the memory of the value, which the summary merges (MemoryUniformity.Summarize) unless a
    /// struct it holds leaves the method (<see cref="Check"/>), and passes on to the caller when exported.
    /// </summary>
    public ImmutableArray<(ISimpleAssignmentOperation Assignment, bool Exported)>.Builder Aliases { get; } =
        ImmutableArray.CreateBuilder<(ISimpleAssignmentOperation Assignment, bool Exported)>();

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
        if (CalleesDetach(reader, _callees, _types, ref storesStructs) ||
            RefCallsDetach(reader, _refCalls, held, exported))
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
    public void AddFlowAliases(UniformityValueReader reader, ImmutableArray<FieldAlias>.Builder aliases,
        ImmutableArray<ITypeSymbol>.Builder structs)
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
            ICompoundAssignmentOperation { OperatorMethod: { } compoundOperator } compound =>
                KeepCallee(compoundOperator) && KeepAssigned(compound, operation, type, bare),
            IFlowCaptureOperation or IIsNullOperation or IIsPatternOperation => true,
            ISimpleAssignmentOperation { IsRef: true } => false,
            IAssignmentOperation assignment => KeepAssigned(assignment, operation, type, bare),
            { Kind: OperationKind.None } pointed => IsPointerLocation(pointed),
            { } parent => IsKeptByCall(parent, operation, bare)
        };
    }

    // An operand of an operator or conversion (a user-defined one is a callee), or an argument or receiver of a call
    private bool IsKeptByCall(IOperation parent, IOperation operation, bool bare) => parent switch
    {
        IBinaryOperation { OperatorMethod: { } binaryOperator } => KeepCallee(binaryOperator),
        IUnaryOperation { OperatorMethod: { } unaryOperator } => KeepCallee(unaryOperator),
        IIncrementOrDecrementOperation { OperatorMethod: { } increment } => KeepCallee(increment),
        IConversionOperation { OperatorMethod: { } conversionOperator } => KeepCallee(conversionOperator),
        IBinaryOperation => true,
        IConversionOperation conversion => HoldsMemory(conversion.Type) && IsBare(conversion.Type) == bare,
        IArgumentOperation { Parent: IInvocationOperation invocation } argument =>
            KeepCallee(invocation.TargetMethod) && AddRefCall(argument, invocation.TargetMethod, bare),
        IArgumentOperation { Parent: IObjectCreationOperation { Constructor: { } constructor } } argument =>
            KeepCallee(constructor) && AddRefCall(argument, constructor, bare),
        IInvocationOperation invocation => invocation.Instance == operation &&
            KeepCallee(invocation.TargetMethod) && AddReceiverCall(operation, invocation.TargetMethod, bare),
        _ => false
    };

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
            _refCalls.Add((callee, AliasRoots.GetRoot(value, _madeHere), type));
            RefArgumentTypes.Add(type);
        }
    }

    // Bare memory assigned to a field of a struct the method holds or a ref parameter reaches: kept, as the summary
    // merges the field with the memory of the value (and passes it on for a ref parameter)
    private bool AddAlias(IAssignmentOperation assignment)
    {
        var root = AliasRoots.GetAliasRoot(assignment, _madeHere);
        if (root == AliasRoot.None)
        {
            return false;
        }

        Aliases.Add(((ISimpleAssignmentOperation)assignment, root == AliasRoot.RefParameter));
        return true;
    }

    private bool IsHeldField(IAssignmentOperation assignment) =>
        AliasRoots.GetAliasRoot(assignment, _madeHere) != AliasRoot.None;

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
        var written = (reference.Parent is IAssignmentOperation assignment && assignment.Target == reference) ||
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

    private static bool IsPlainLocal(IOperation operation) =>
        Unwrap(operation) is ILocalReferenceOperation { Local.IsRef: false };

    private static bool IsElement(IOperation operation) =>
        Unwrap(operation) is IArrayElementReferenceOperation or
            IPropertyReferenceOperation { Property.IsIndexer: true };

    private bool HoldsMemory(ITypeSymbol? type) => _types.HoldsMemory(type);
}
