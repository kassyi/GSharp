using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using static Kassyi.GSharp.Compiler.Analysis.MemoryOperations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The walks of <see cref="MemoryUniformity"/> while the graph is recorded: what a local refers to, what a call may
/// write, and the value indices of the memories an operation names.
/// </summary>
internal static class MemoryRecording
{
    // ref int r = ref <location>: a location of memory (or a field of one) is followed; a variable of the thread (a
    // local, a by-value parameter, the receiver, a field of either) is not memory; anything else (a pointer) may be
    // any memory
    public static void Bind(MemoryValues values, MemoryReferences references, ILocalSymbol refLocal, IOperation value)
    {
        value = ContainingFieldLocation(value);
        if (IsLocation(value))
        {
            AllocateLocation(values, value);
            references.AddSource(refLocal, value);
        }
        else if (value is not (ILocalReferenceOperation or IParameterReferenceOperation or IFieldReferenceOperation or
                 IInstanceReferenceOperation))
        {
            references.AddUnknownTarget(refLocal);
            values.DefineUnfollowed();
        }
    }

    // <local> = <value> for a local of array, span or SharedMemory<T> type: a copy of a reference to memory is the same
    // memory, also through a flow capture (c ? a : b) or a call that returns memory (Gpu.NotNull(a), new Span<T>(a),
    // a.Slice(i)), which refers to the memory of its arguments (MemoryResolver); a SharedMemory<T> made here is a
    // memory of its own; any other array (a stack array) belongs to the thread
    public static void Hold(MemoryValues values, MemoryReferences references, ILocalSymbol local, IOperation value)
    {
        if (GetName(value) is { } name)
        {
            AllocateName(values, name);
            references.AddSource(local, value);
        }
        else if (Unwrap(value) is IFlowCaptureReferenceOperation)
        {
            references.AddSource(local, value);
        }
        else if (local.Type.IsSharedMemoryType())
        {
            values.MemoryOf(local);
        }
        else if (IsMemoryCall(value))
        {
            AllocateCallOperands(values, value);
            references.AddSource(local, value);
        }
    }

    /// <summary>
    /// <c>s.Field = value</c> on a struct only the method holds (FieldAttachment.Aliases): the field and the memory of
    /// the value, which the summary merges.
    /// </summary>
    public static void AllocateAlias(MemoryValues values, ISimpleAssignmentOperation alias)
    {
        AllocateReference(values, alias.Target);
        AllocateReference(values, alias.Value);
    }

    /// <summary>
    /// The memory of each field of a struct passed by ref (and of the structs it holds), whose fields a callee may
    /// alias (FieldAttachment).
    /// </summary>
    public static void AllocateFields(MemoryValues values, ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { IsValueType: true, IsRefLikeType: false } structType)
        {
            AddFieldTargets(values, structType, ImmutableArray.CreateBuilder<MemoryCallTarget>(),
                new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));
        }
    }

    // The memories that the operands of a call returning memory name, also through a nested call
    private static void AllocateCallOperands(MemoryValues values, IOperation call)
    {
        foreach (var operand in Unwrap(call).ChildOperations)
        {
            var value = operand is IArgumentOperation argument ? argument.Value : operand;
            // A pointer first, also one passed by reference: a span made over it may be any memory (MemoryResolver),
            // also a field the method does not name
            if (value.Type is IPointerTypeSymbol || Unwrap(value).Type is IPointerTypeSymbol)
            {
                values.DefineUnfollowed();
            }
            else if (IsReferenceToLocation(operand))
            {
                AllocateLocation(values, ContainingFieldLocation(value));
            }
            else
            {
                AllocateReference(values, value);
            }
        }
    }

    // <capture> = <value>: a flow capture refers to what it holds as a local would: a reference to memory (the array
    // of alias = c ? a : b), a location (the element a[i] of a[i] = c ? x : y, captured before the value branches and
    // then assigned through the capture), or another capture. The receiver of a with expression is captured as the
    // copy the expression changes, so its location is not one the capture writes
    public static void Capture(MemoryValues values, MemoryReferences references, IFlowCaptureOperation capture)
    {
        var value = capture.Value;
        if (GetName(value) is { } name)
        {
            AllocateName(values, name);
        }
        else if (IsLocation(ContainingFieldLocation(value)) && capture.Syntax.Parent is not WithExpressionSyntax)
        {
            AllocateLocation(values, ContainingFieldLocation(value));
        }
        else if (IsMemoryCall(value))
        {
            AllocateCallOperands(values, value);
        }
        else if (Unwrap(value) is not IFlowCaptureReferenceOperation)
        {
            return;
        }

        references.AddCaptureSource(capture.Id, value);
    }

    // What a call may write: its by-reference locations, the element a struct member is called on, the memory of its
    // receiver and arguments, and the fields of a struct argument or receiver, nested structs included
    public static ImmutableArray<MemoryCallTarget> CollectCallTargets(MemoryValues values,
        IInvocationOperation invocation)
    {
        var targets = ImmutableArray.CreateBuilder<MemoryCallTarget>();
        AddByReferenceTargets(values, invocation, targets);
        if (invocation.Instance is { } instance)
        {
            AddReceiverLocationTarget(values, invocation.TargetMethod, instance, targets);
            AddReferenceTarget(values, instance, MemoryCallTargetKind.Receiver, ordinal: -1, targets);
        }

        foreach (var argument in invocation.Arguments)
        {
            AddReferenceTarget(values, argument.Value, MemoryCallTargetKind.Argument, argument.Parameter?.Ordinal ?? -1,
                targets);
        }

        return targets.ToImmutable();
    }

    // M(ref a[i]), M(out a[i].X): the location the callee writes through its parameter
    private static void AddByReferenceTargets(MemoryValues values, IInvocationOperation invocation,
        ImmutableArray<MemoryCallTarget>.Builder targets)
    {
        foreach (var argument in invocation.Arguments)
        {
            var value = ContainingFieldLocation(argument.Value);
            if (argument.Parameter is { RefKind: RefKind.Ref or RefKind.Out } parameter && IsLocation(value))
            {
                AllocateLocation(values, value);
                targets.Add(new MemoryCallTarget(MemoryCallTargetKind.ByReference, value, Ordinal: parameter.Ordinal));
            }
        }
    }

    // a[i].Bump(), a[i].Inner.Bump(): a member of a struct that is not readonly runs on the element itself (through
    // fields) and may write it through this; a[i].P.Bump() runs on the copy the getter of P returns
    private static void AddReceiverLocationTarget(MemoryValues values, IMethodSymbol method, IOperation instance,
        ImmutableArray<MemoryCallTarget>.Builder targets)
    {
        if (method is not { IsStatic: false, IsReadOnly: false, ContainingType.IsValueType: true } ||
            method.ContainingType.IsReadOnly)
        {
            return;
        }

        var location = ContainingFieldLocation(instance);
        if (IsLocation(location))
        {
            AllocateLocation(values, location);
            targets.Add(new MemoryCallTarget(MemoryCallTargetKind.ReceiverLocation, location, Ordinal: -1));
        }
    }

    // Gives the memories that a location names directly a value index, before the graph is solved; the locals it
    // reaches were given theirs where they were assigned
    public static void AllocateLocation(MemoryValues values, IOperation location)
    {
        switch (location)
        {
            case IArrayElementReferenceOperation array:
                AllocateReference(values, array.ArrayReference);
                break;
            case IPropertyReferenceOperation { Property.IsIndexer: true, Instance: { } instance }:
                AllocateReference(values, instance);
                break;
            case IParameterReferenceOperation { Parameter: var parameter }:
                values.MemoryOf(parameter);
                break;
            case IInvocationOperation invocation:
                AllocateArguments(values, invocation);
                break;
            case var pointed when IsPointerLocation(pointed):
                values.DefineUnfollowed();
                break;
        }
    }

    // The arguments of a call that returns by reference: the locations and memory it may return a reference into
    private static void AllocateArguments(MemoryValues values, IInvocationOperation invocation)
    {
        foreach (var argument in invocation.Arguments)
        {
            var value = Unwrap(argument.Value);
            if (IsLocation(value))
            {
                AllocateLocation(values, value);
            }
            else
            {
                AllocateReference(values, value);
            }
        }
    }

    // A reference to memory passed to a call, or a struct whose fields reach memory
    private static void AddReferenceTarget(MemoryValues values, IOperation reference, MemoryCallTargetKind kind,
        int ordinal, ImmutableArray<MemoryCallTarget>.Builder targets)
    {
        if (GetName(reference) is { } name)
        {
            AllocateName(values, name);
            targets.Add(new MemoryCallTarget(kind, Unwrap(reference), Ordinal: ordinal));
        }
        else if (IsMemoryCall(reference))
        {
            // Memory a call returns passed straight on (M(new Span<int>(a)), M(a.AsSpan())): the memory of its operands
            AllocateCallOperands(values, reference);
            targets.Add(new MemoryCallTarget(kind, Unwrap(reference), Ordinal: ordinal));
        }
        else if (reference.Type is INamedTypeSymbol { IsValueType: true, IsRefLikeType: false } structType)
        {
            AddFieldTargets(values, structType, targets, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));
        }
    }

    // Each field of a struct (and of the structs it holds) that reaches memory
    private static void AddFieldTargets(MemoryValues values, INamedTypeSymbol type,
        ImmutableArray<MemoryCallTarget>.Builder targets, HashSet<ITypeSymbol> visited)
    {
        if (GrowingGenericStructs.IsLargerConstruction(type, visited) || !visited.Add(type))
        {
            return;
        }

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field)
            {
                AddFieldTarget(values, field, targets, visited);
            }
        }
    }

    // A field that holds memory is a target (an auto-property is named by the property, as its readers name it); a
    // struct field is followed into its own fields. The property of a backing field whose getter returns another field
    // has no key of the callee's summary (MemoryValues.TryGetFieldKey): its readers may reach any field
    private static void AddFieldTarget(MemoryValues values, IFieldSymbol field,
        ImmutableArray<MemoryCallTarget>.Builder targets, HashSet<ITypeSymbol> visited)
    {
        if (IsMemoryType(field.Type))
        {
            var name = StructAbiMembers.TryGetBackingFieldProperty(field, out var property)
                ? property
                : (ISymbol)field;
            targets.Add(new MemoryCallTarget(MemoryCallTargetKind.Field, null, values.MemoryOf(name),
                Field: MemoryValues.TryGetFieldKey(name, out var key) ? key : null));
        }
        else if (field.Type is INamedTypeSymbol { IsValueType: true, IsRefLikeType: false } nested)
        {
            AddFieldTargets(values, nested, targets, visited);
        }
    }

    private static void AllocateReference(MemoryValues values, IOperation reference)
    {
        if (GetName(reference) is { } name)
        {
            AllocateName(values, name);
        }
        else if (IsMemoryCall(reference))
        {
            AllocateCallOperands(values, reference);
        }
    }

    // Locals are memories only where Hold made them one
    private static void AllocateName(MemoryValues values, ISymbol name)
    {
        if (name is not ILocalSymbol)
        {
            values.MemoryOf(name);
        }
    }
}
