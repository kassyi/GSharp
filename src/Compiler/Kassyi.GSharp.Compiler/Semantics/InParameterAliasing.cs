namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Decides which <c>in</c> and <c>ref readonly</c> parameters of a kernel the kernel receives by address, because
/// another argument may write the memory they refer to. C# passes <c>in</c> as a reference, so a write through any other
/// reference to the same memory shows through it, whatever type the writer sees the memory as (<c>Unsafe.As</c>,
/// <c>MemoryMarshal.Cast</c>, an explicit-layout union, an element of an array that a struct argument holds).
/// </summary>
/// <remarks>
/// A kernel with such a parameter is emitted twice: the parameter by value (the launch has no alias, the fast form) and
/// by address (the launch passes the same memory twice). Every other <c>in</c> parameter of a kernel is a value.
/// </remarks>
internal static class InParameterAliasing
{
    /// <summary>
    /// Whether <paramref name="parameter"/> is an <c>in</c> or <c>ref readonly</c> parameter of a kernel (not an array,
    /// span or other <c>ref struct</c>) that may refer to memory another parameter of the kernel writes:
    /// <c>∃ p ≠ q, ∃ U ∈ <see cref="GetWritableRegions"/>(p): <see cref="MayOverlap"/>(type(q), U)</c>.
    /// </summary>
    public static bool IsAliasable(IParameterSymbol parameter) =>
        TryFindWitness(parameter, out _, out _);

    /// <summary>
    /// Whether <paramref name="parameter"/> is an <c>in</c> or <c>ref readonly</c> parameter of a kernel that is no array,
    /// span or other <c>ref struct</c>: the managed launcher takes it by reference (<c>in</c>) whether or not it is
    /// <see cref="IsAliasable"/>, so that a change of the rule never changes the launcher a caller compiles against.
    /// </summary>
    public static bool IsInReferenceOfKernel(IParameterSymbol parameter) =>
        parameter is { RefKind: RefKind.In or RefKind.RefReadOnlyParameter, ContainingSymbol: IMethodSymbol kernel } &&
        kernel.HasAttribute(KnownAttributes.GpuKernel) &&
        !parameter.Type.IsArrayLikeType() &&
        !parameter.Type.IsRefLikeType;

    /// <summary>
    /// <see cref="IsAliasable"/>, with the evidence: the other parameter whose writable region the <c>in</c> parameter
    /// may overlap, and the element type of that region.
    /// </summary>
    public static bool TryFindWitness(
        IParameterSymbol parameter,
        [NotNullWhen(true)] out IParameterSymbol? other,
        [NotNullWhen(true)] out ITypeSymbol? region)
    {
        other = null;
        region = null;
        if (!IsInReferenceOfKernel(parameter) || parameter.ContainingSymbol is not IMethodSymbol kernel)
        {
            return false;
        }

        // One set of the struct types walked for the whole kernel: a struct is searched once, whoever holds it
        var entered = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        var regions = ImmutableArray.CreateBuilder<ITypeSymbol>();
        foreach (var candidate in kernel.Parameters)
        {
            if (candidate.Ordinal == parameter.Ordinal)
            {
                continue;
            }

            regions.Clear();
            CollectWritableRegions(candidate, entered, regions);
            foreach (var type in regions)
            {
                if (MayOverlap(parameter.Type, type))
                {
                    other = candidate;
                    region = type;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The element types of the memory the kernel can write through <paramref name="parameter"/>:
    /// <list type="bullet">
    /// <item><description><c>ref</c> / <c>out</c> <c>U</c>: <c>U</c> and what <c>U</c> holds.</description></item>
    /// <item><description>A writable array, span or view (<c>[In]</c> included, the kernel writes it): its element and what the element holds.</description></item>
    /// <item><description>A read-only array-like (<c>ReadOnlySpan</c>, <c>ReadOnlyMemory</c>, <c>ImmutableArray</c>, <c>[GpuReadOnly]</c>) or a struct by value or <c>in</c>: only what it holds, as its own bytes are a copy or read-only.</description></item>
    /// <item><description>A pointer <c>T*</c>: <c>T</c> (on the CPU paths it may point into host memory).</description></item>
    /// </list>
    /// What a type holds is the elements of the arrays and views among its fields, at any depth.
    /// </summary>
    public static ImmutableArray<ITypeSymbol> GetWritableRegions(IParameterSymbol parameter)
    {
        var regions = ImmutableArray.CreateBuilder<ITypeSymbol>();
        CollectWritableRegions(parameter, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), regions);
        return regions.ToImmutable();
    }

    /// <summary>
    /// Whether a view of <paramref name="view"/> and a region of <paramref name="region"/> elements may share bytes.
    /// </summary>
    /// <remarks>
    /// Always <see langword="true"/>: .NET does not separate the memory a reference reaches by type (the JIT's
    /// <c>ByrefExposed</c> memory), and two types without references can be laid over each other whatever they are.
    /// Narrowing it would rest on the host layout of a type that holds references, which the CLR chooses, and a wrong
    /// "no overlap" reads a stale value without a diagnostic.
    /// </remarks>
    public static bool MayOverlap(ITypeSymbol view, ITypeSymbol region) => true;

    private static void CollectWritableRegions(
        IParameterSymbol parameter,
        HashSet<ITypeSymbol> entered,
        ImmutableArray<ITypeSymbol>.Builder regions)
    {
        var type = parameter.Type;
        if (parameter.RefKind is RefKind.Ref or RefKind.Out)
        {
            regions.Add(type);
        }

        if (type is IPointerTypeSymbol pointer)
        {
            regions.Add(pointer.PointedAtType);
            return;
        }

        CollectHeld(type, parameter.HasAttribute(KnownAttributes.GpuReadOnly), entered, regions);
    }

    // The elements of the arrays and views that type is or holds in its fields. A struct is searched once per walk, as
    // no struct holds itself by value but an array element may be the struct that holds the array
    private static void CollectHeld(
        ITypeSymbol type,
        bool isReadOnly,
        HashSet<ITypeSymbol> entered,
        ImmutableArray<ITypeSymbol>.Builder regions)
    {
        var unwrapped = type.UnwrapNullable();
        if (unwrapped.TryGetArrayLikeElementType(out var element))
        {
            if (!isReadOnly && !IsReadOnlyContainer(unwrapped))
            {
                regions.Add(element);
            }

            CollectHeld(element, isReadOnly: false, entered, regions);
            return;
        }

        if (unwrapped is not INamedTypeSymbol { TypeKind: TypeKind.Struct } named ||
            !TypeLayoutCalculator.IsUserStruct(named) ||
            GrowingGenericStructs.IsLargerConstruction(named, entered) ||
            !entered.Add(named))
        {
            return;
        }

        foreach (var member in StructAbiMembers.Get(named))
        {
            CollectHeld(member.Type, member.Symbol.HasAttribute(KnownAttributes.GpuReadOnly), entered, regions);
        }
    }

    /// <summary>
    /// Whether <paramref name="type"/> is <c>ReadOnlySpan&lt;T&gt;</c>, <c>ReadOnlyMemory&lt;T&gt;</c> or
    /// <c>ImmutableArray&lt;T&gt;</c>, whose elements the kernel cannot write.
    /// </summary>
    internal static bool IsReadOnlyContainer(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: TypeConstants.ReadOnlySpanType or "ReadOnlyMemory" or "ImmutableArray" } named &&
        (named.ContainingNamespace.IsSystemNamespace() || named.ContainingNamespace.IsSystemCollectionsImmutable());
}
