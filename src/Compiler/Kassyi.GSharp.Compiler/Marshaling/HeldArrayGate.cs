namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Whether the caller of a kernel can see an array that the kernel assigned to a <c>T[]</c> field of a struct, or one
/// that a struct argument holds and the kernel assigned to a <c>ref</c> / <c>out</c> array parameter: only then do its
/// launchers record the arrays of the launch and resolve such an assignment against them (<see cref="HeldArrayWriteBack"/>).
/// </summary>
/// <remarks>
/// The decision reads the parameter types only, never the kernel's body: a body analysis misses writes through an
/// element (<c>pairs[0].Items = x</c>) and writes inside device functions. A launch of any other kernel is the launch
/// the kernel had before held arrays were resolved, and its struct methods are those overloads.
/// </remarks>
internal static class HeldArrayGate
{
    /// <summary>
    /// Whether a parameter of <paramref name="kernel"/> lets the caller see an array the kernel assigned:
    /// <list type="bullet">
    /// <item>a <c>ref</c> / <c>out</c> struct, or <c>Nullable</c> of one, that holds a <c>T[]</c> at any depth of
    /// struct fields;</item>
    /// <item>an array-like parameter whose elements are structs that hold arrays (the caller shares the elements),
    /// unless it is read-only (<c>ReadOnlySpan</c>, <c>ReadOnlyMemory</c>, <c>ImmutableArray</c>);</item>
    /// <item>a struct of any ref kind that holds such an array of elements that hold arrays (the caller shares the
    /// elements);</item>
    /// <item>a <c>ref</c> / <c>out</c> array-like parameter whose element type is that of a <c>T[]</c> that another
    /// parameter holds, which the kernel may assign to it.</item>
    /// </list>
    /// The result is not one of them: a launchable result type is unmanaged and holds no array.
    /// </summary>
    public static bool Resolves(IMethodSymbol kernel)
    {
        var walk = new Walk();
        foreach (var parameter in kernel.Parameters)
        {
            var type = parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type;
            var isReference = parameter.RefKind is RefKind.Ref or RefKind.Out;
            if ((isReference && walk.HoldsArray(type, null, ofHolders: false)) ||
                IsArrayOfHolders(type, walk) ||
                walk.HoldsArray(type, null, ofHolders: true) ||
                (isReference && type.TryGetArrayLikeElementType(out var element) &&
                 AnotherHolds(kernel, parameter, element, walk)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a parameter of the kernel other than <paramref name="arrayParameter"/> may hold a <c>T[]</c> of
    /// <paramref name="element"/>, in a struct field at any depth or in the elements of an array-like parameter or field:
    /// the arguments whose marshaling may meet the array <paramref name="arrayParameter"/> passes.
    /// </summary>
    public static bool IsHeldByAnother(IParameterSymbol arrayParameter, ITypeSymbol element) =>
        arrayParameter.ContainingSymbol is IMethodSymbol kernel &&
        AnotherHolds(kernel, arrayParameter, element, new Walk());

    // An array-like type whose elements are structs that hold a T[] at any depth of struct fields, and that the kernel
    // can write (not ReadOnlySpan, ReadOnlyMemory or ImmutableArray)
    private static bool IsArrayOfHolders(ITypeSymbol type, Walk walk) =>
        !InParameterAliasing.IsReadOnlyContainer(type) &&
        type.TryGetArrayLikeElementType(out var element) &&
        walk.HoldsArray(element, null, ofHolders: false);

    // Whether a parameter other than the array parameter holds a T[] of its element type, in a struct field at any depth
    // or in the elements of an array-like parameter or field
    private static bool AnotherHolds(IMethodSymbol kernel, IParameterSymbol arrayParameter, ITypeSymbol element,
        Walk walk)
    {
        foreach (var other in kernel.Parameters)
        {
            if (other.Ordinal == arrayParameter.Ordinal)
            {
                continue;
            }

            var type = other.Type.UnwrapNullableArrayLike() ?? other.Type;
            if (type.TryGetArrayLikeElementType(out var otherElement))
            {
                type = otherElement;
            }

            if (walk.HoldsArray(type, element, ofHolders: false))
            {
                return true;
            }
        }

        return false;
    }

    // [WHY] Each query visits a struct type once per ofHolders value: a struct that holds itself (CS0523, which the IDE
    // compiles while it is typed) ends there, and one that holds a type several times, at several depths, costs no more
    // than once. A type met again either is still being walked, whose walk finds what this visit would, or was walked
    // and held nothing. A generic struct that holds itself with other type arguments (S<T> holding S<S<T>>) is a new
    // type at each depth, which the depth bound ends; the bound answers true, as a type it cut off may hold an array
    // (resolving costs time only, missing a holder loses the caller's array).
    private sealed class Walk
    {
        private const int MaxDepth = 16;

        private readonly HashSet<ITypeSymbol> _plain = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> _ofHolders = new(SymbolEqualityComparer.Default);

        // Whether the user struct type (or Nullable of one) holds, in a field at any depth of struct fields, a T[] (whose
        // element is element when given), or with ofHolders an array-like field whose elements hold a T[]; with an
        // element, the elements of an array-like field are walked as well (the array the kernel assigns may be held
        // there). Without ofHolders only a T[] field matches, not a view field (Memory<T>, ArraySegment<T>); for the
        // element query (IsHeldByAnother) that is because a view's marshaling makes a copy of its own on the CPU and
        // the device (ArrayViewFieldEmitter) instead of looking up the launch's arrays, so pinning the argument early
        // would not let it share the argument's shadow. With ofHolders, a writable view whose elements hold a T[]
        // (Memory<Holder>) still counts, and the element query still walks the elements of a view
        public bool HoldsArray(ITypeSymbol type, ITypeSymbol? element, bool ofHolders)
        {
            _plain.Clear();
            _ofHolders.Clear();
            return Holds(type, element, ofHolders, 0);
        }

        private bool Holds(ITypeSymbol type, ITypeSymbol? element, bool ofHolders, int depth)
        {
            if (depth > MaxDepth)
            {
                return true;
            }

            if (type.UnwrapNullable() is not INamedTypeSymbol { TypeKind: TypeKind.Struct } named ||
                !TypeLayoutCalculator.IsUserStruct(named) ||
                !(ofHolders ? _ofHolders : _plain).Add(named))
            {
                return false;
            }

            foreach (var member in StructAbiMembers.Get(named))
            {
                var memberType = member.Type.UnwrapNullableArrayLike() ?? member.Type;
                if (memberType.TryGetArrayLikeElementType(out var memberElement))
                {
                    if (ofHolders
                            ? !InParameterAliasing.IsReadOnlyContainer(memberType) &&
                              Holds(memberElement, null, ofHolders: false, depth + 1)
                            : memberType is IArrayTypeSymbol &&
                              (element is null || SymbolEqualityComparer.Default.Equals(memberElement, element)))
                    {
                        return true;
                    }

                    if (element is not null && Holds(memberElement, element, ofHolders: false, depth + 1))
                    {
                        return true;
                    }

                    continue;
                }

                if (Holds(memberType, element, ofHolders, depth + 1))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
