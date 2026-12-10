using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using static Kassyi.GSharp.Compiler.Analysis.MemoryOperations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The walk of <see cref="MemoryUniformity"/> from a location or reference, through the locals that refer to memory,
/// to the memories it reaches.
/// </summary>
internal static class MemoryResolver
{
    // The memories a location reaches, through the locals that refer to memory; all of them for a ref local bound to a
    // location that is not followed
    public static ImmutableArray<int> Resolve(MemoryValues values, MemoryReferences references, IOperation location)
    {
        location = Unwrap(location);
        if (references.TryGetResolved(location, out var resolved))
        {
            return resolved;
        }

        var memories = new HashSet<int>();
        var all = false;
        references.StartResolution();
        CollectLocation(values, references, location, memories,
            new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default), ref all);
        resolved = all ? values.GetAllMemory() : ImmutableArray.CreateRange(memories);
        references.AddResolved(location, resolved);
        return resolved;
    }

    // The memories a reference to memory (an array, span or SharedMemory<T>) reaches
    public static ImmutableArray<int> ResolveReference(MemoryValues values, MemoryReferences references,
        IOperation reference)
    {
        reference = Unwrap(reference);
        if (references.TryGetResolved(reference, out var resolved))
        {
            return resolved;
        }

        var memories = new HashSet<int>();
        var all = false;
        references.StartResolution();
        CollectReference(values, references, reference, memories,
            new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default), ref all);
        resolved = all ? values.GetAllMemory() : ImmutableArray.CreateRange(memories);
        references.AddResolved(reference, resolved);
        return resolved;
    }

    /// <summary>
    /// The memories of the field an alias assigns (FieldAttachment.Aliases) and of the value it assigns, or
    /// <paramref name="all"/> when the value may be any memory.
    /// </summary>
    public static HashSet<int> ResolveAlias(MemoryValues values, MemoryReferences references,
        ISimpleAssignmentOperation alias, out bool all)
    {
        var memories = new HashSet<int>();
        var visited = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        all = false;
        references.StartResolution();
        CollectReference(values, references, alias.Target, memories, visited, ref all);
        CollectReference(values, references, alias.Value, memories, visited, ref all);
        return memories;
    }

    /// <summary>
    /// The memories of every field of a struct (and of the structs it holds), or <paramref name="all"/> when one may
    /// be any memory.
    /// </summary>
    public static HashSet<int> ResolveStructFields(MemoryValues values, ITypeSymbol type, out bool all)
    {
        var memories = new HashSet<int>();
        all = false;
        if (type is INamedTypeSymbol { IsValueType: true } structType)
        {
            CollectStructFields(values, structType, memories, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default),
                ref all);
        }
        else
        {
            all = true;
        }

        return memories;
    }

    private static void CollectLocation(MemoryValues values, MemoryReferences references, IOperation location,
        HashSet<int> memories, HashSet<ILocalSymbol> visited, ref bool all)
    {
        switch (Unwrap(location))
        {
            case IArrayElementReferenceOperation array:
                CollectReference(values, references, array.ArrayReference, memories, visited, ref all);
                break;
            case IPropertyReferenceOperation { Property.IsIndexer: true, Instance: { } instance }:
                CollectReference(values, references, instance, memories, visited, ref all);
                break;
            case ILocalReferenceOperation { Local: { IsRef: true } refLocal }:
                all |= references.HasUnknownTarget(refLocal);
                CollectSources(values, references, refLocal, memories, visited, isLocation: true, ref all);
                break;
            case IParameterReferenceOperation { Parameter: var parameter }
                when values.TryGetIndex(parameter, out var index):
                memories.Add(index);
                break;
            case IFlowCaptureReferenceOperation capture:
                CollectCaptureSources(values, references, capture, memories, visited, ref all);
                break;
            case var pointed when IsPointerLocation(pointed):
                all = true;
                break;
            case IInvocationOperation invocation:
                CollectArguments(values, references, invocation, memories, visited, ref all);
                break;
        }
    }

    // The locations and memory that a call returning by reference may return a reference into
    private static void CollectArguments(MemoryValues values, MemoryReferences references,
        IInvocationOperation invocation, HashSet<int> memories, HashSet<ILocalSymbol> visited, ref bool all)
    {
        foreach (var argument in invocation.Arguments)
        {
            var value = Unwrap(argument.Value);
            if (argument.Value.Type is IPointerTypeSymbol || value.Type is IPointerTypeSymbol)
            {
                // A pointer argument (by value, in, ref readonly or ref, also one read from a ref parameter or ref
                // local), that the call may return a reference into: any memory, as for a ref local bound to it
                // (MemoryRecording.Bind)
                all = true;
            }
            else if (IsLocation(value))
            {
                CollectLocation(values, references, value, memories, visited, ref all);
            }
            else if (IsPointerLocation(ContainingFieldLocation(value)) ||
                     (argument.Parameter is { RefKind: RefKind.Ref } && value is not (ILocalReferenceOperation
                         or IParameterReferenceOperation or IFieldReferenceOperation
                         or IInstanceReferenceOperation)))
            {
                // A field of a location reached through a pointer (ref cell->X), or a ref argument the analysis does
                // not follow: any memory
                all = true;
            }
            else
            {
                CollectReference(values, references, value, memories, visited, ref all);
            }
        }
    }

    private static void CollectReference(MemoryValues values, MemoryReferences references, IOperation reference,
        HashSet<int> memories, HashSet<ILocalSymbol> visited, ref bool all)
    {
        if (Unwrap(reference) is IFlowCaptureReferenceOperation capture)
        {
            CollectCaptureSources(values, references, capture, memories, visited, ref all);
            return;
        }

        if (IsMemoryCall(reference))
        {
            CollectCallOperands(values, references, Unwrap(reference), memories, visited, ref all);
            return;
        }

        if (GetName(reference) is not { } name)
        {
            return;
        }

        if (values.TryGetIndex(name, out var index))
        {
            memories.Add(index);
        }

        if (name is ILocalSymbol local)
        {
            CollectSources(values, references, local, memories, visited, isLocation: false, ref all);
        }
    }

    // A call that returns memory (Gpu.NotNull(a), new Span<T>(a), a.Slice(i)) refers to the memory of its arguments
    // and receiver (each field of a struct among them, which the call may return; the memory of an element passed by
    // reference, new Span<T>(ref a[0])); a pointer among them to any memory
    private static void CollectCallOperands(MemoryValues values, MemoryReferences references, IOperation call,
        HashSet<int> memories, HashSet<ILocalSymbol> visited, ref bool all)
    {
        foreach (var operand in call.ChildOperations)
        {
            var value = operand is IArgumentOperation argument ? argument.Value : operand;
            // A pointer first, also one passed by reference, which may reach any memory
            if (value.Type is IPointerTypeSymbol || Unwrap(value).Type is IPointerTypeSymbol)
            {
                all = true;
            }
            else if (IsReferenceToLocation(operand))
            {
                CollectLocation(values, references, ContainingFieldLocation(value), memories, visited, ref all);
            }
            else if (value.Type is INamedTypeSymbol { IsValueType: true } structType && !IsMemoryType(structType))
            {
                CollectStructFields(values, structType, memories,
                    new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), ref all);
            }
            else if (IsMemoryType(value.Type) || IsMemoryType(Unwrap(value).Type))
            {
                CollectReference(values, references, value, memories, visited, ref all);
            }
        }
    }

    // The memory of each field of a struct (and of the structs it holds), as MemoryRecording.AddFieldTargets names it
    // (an auto-property by the property); a field not named so, or one of pointer or type parameter type, may be any
    // memory
    private static void CollectStructFields(MemoryValues values, INamedTypeSymbol type, HashSet<int> memories,
        HashSet<ITypeSymbol> visited, ref bool all)
    {
        if (GrowingGenericStructs.IsLargerConstruction(type, visited) || !visited.Add(type))
        {
            return;
        }

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field)
            {
                CollectField(values, field, memories, visited, ref all);
            }
        }
    }

    private static void CollectField(MemoryValues values, IFieldSymbol field, HashSet<int> memories,
        HashSet<ITypeSymbol> visited, ref bool all)
    {
        if (IsMemoryType(field.Type))
        {
            var name = StructAbiMembers.TryGetBackingFieldProperty(field, out var property)
                ? property
                : (ISymbol)field;
            if (values.TryGetIndex(name, out var index))
            {
                memories.Add(index);
            }
            else
            {
                all = true;
            }
        }
        else if (field.Type is IPointerTypeSymbol or ITypeParameterSymbol { HasUnmanagedTypeConstraint: false })
        {
            all = true;
        }
        else if (field.Type is INamedTypeSymbol { IsValueType: true } nested)
        {
            CollectStructFields(values, nested, memories, visited, ref all);
        }
    }

    // A flow capture refers to the references and locations captured into it (a capture of a capture is followed in
    // turn, each capture once per resolution)
    private static void CollectCaptureSources(MemoryValues values, MemoryReferences references,
        IFlowCaptureReferenceOperation capture, HashSet<int> memories, HashSet<ILocalSymbol> visited, ref bool all)
    {
        if (!references.TryGetCaptureSources(capture.Id, out var sources) || !references.VisitCapture(capture.Id))
        {
            return;
        }

        foreach (var source in sources)
        {
            if (IsLocation(ContainingFieldLocation(source)))
            {
                CollectLocation(values, references, ContainingFieldLocation(source), memories, visited, ref all);
            }
            else
            {
                CollectReference(values, references, source, memories, visited, ref all);
            }
        }
    }

    private static void CollectSources(MemoryValues values, MemoryReferences references, ILocalSymbol local,
        HashSet<int> memories, HashSet<ILocalSymbol> visited, bool isLocation, ref bool all)
    {
        if (!visited.Add(local) || !references.TryGetSources(local, out var sources))
        {
            return;
        }

        foreach (var source in sources)
        {
            if (isLocation)
            {
                CollectLocation(values, references, source, memories, visited, ref all);
            }
            else
            {
                CollectReference(values, references, source, memories, visited, ref all);
            }
        }
    }
}
