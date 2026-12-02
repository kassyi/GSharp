namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Collects the user structs that device code uses and orders them so that each struct is defined after the structs
/// it depends on.
/// </summary>
internal static class StructOrdering
{
    /// <summary>
    /// Recursively registers referenced struct symbols and their field types to ensure necessary forward definitions
    /// are emitted.
    /// </summary>
    public static void RegisterUsedStructIfApplicable(ITypeSymbol? typeSymbol, ref TranspileContext context) =>
        RegisterUsedStructIfApplicable(
            typeSymbol,
            context.Emitter.CurrentStructType,
            context.Query.SemanticModel.Compilation,
            context.Query.UsedStructs,
            context.Reporter);

    /// <inheritdoc cref="RegisterUsedStructIfApplicable(ITypeSymbol?, ref TranspileContext)"/>
    /// <param name="typeSymbol">The type to register.</param>
    /// <param name="currentStructType">The struct whose type parameters the type may name.</param>
    /// <param name="compilation">The compilation.</param>
    /// <param name="usedStructs">The structs registered so far.</param>
    /// <param name="reporter">Receives the failure of a body that makes a larger construction of a struct each time it runs.</param>
    public static void RegisterUsedStructIfApplicable(
        ITypeSymbol? typeSymbol,
        INamedTypeSymbol? currentStructType,
        Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs,
        Reporter reporter)
    {
        typeSymbol = StructTypeSubstitution.SubstituteTypeParameters(typeSymbol, currentStructType, compilation);
        if (!TryGetUserStruct(typeSymbol, out var namedStruct))
        {
            return;
        }

        // [WHY] A struct written for the definition of a generic struct that creates a larger construction of a struct
        // in use (the `new Deep<Wrap<T>>` of the constructor of Deep<T>) is not registered either: the walk of the
        // bodies has reported it, and each definition would name one more
        if (currentStructType is { IsGenericType: true } writing &&
            IsUnboundedExpansion(writing, namedStruct, compilation, usedStructs))
        {
            return;
        }

        if (GrowingGenericStructs.IsLargerConstruction(namedStruct, usedStructs) ||
            !usedStructs.Add(namedStruct))
        {
            return;
        }

        foreach (var typeArgument in namedStruct.TypeArguments)
        {
            RegisterUsedStructIfApplicable(typeArgument, currentStructType, compilation, usedStructs, reporter);
        }

        foreach (var member in StructAbiMembers.Get(namedStruct))
        {
            RegisterUsedStructIfApplicable(member.Type, currentStructType, compilation, usedStructs, reporter);
        }

        RegisterConversionTypes(namedStruct, currentStructType, compilation, usedStructs, reporter);

        // A struct that only a constructor or accessor body of this struct names (#1158)
        foreach (var (bodyType, origin) in StructBodyDependencies.Get(namedStruct, compilation))
        {
            if (!ReportsUnboundedExpansion(namedStruct, bodyType, origin, currentStructType, compilation, usedStructs,
                    reporter))
            {
                RegisterUsedStructIfApplicable(bodyType, currentStructType, compilation, usedStructs, reporter);
            }
        }
    }

    // Whether created is a larger construction of a struct in use (a construction that grows out of it) that a body of
    // owner makes at every turn of a cycle of type parameters
    private static bool IsUnboundedExpansion(INamedTypeSymbol owner, INamedTypeSymbol created, Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs) =>
        created.IsGenericType &&
        usedStructs
            .AsStackEnumerable()
            .Any(created, static (used, later) => GrowingGenericStructs.GrowsOutOf(later, used)) &&
        GenericExpansion.IsExpandingCreation(owner, created, compilation);

    // [WHY] A body that creates a larger construction of a definition in use, at every turn of a cycle of its type
    // parameters (Deep<T> creating Deep<Wrap<T>>), would register one more construction for ever, and G# emits each
    // construction as a C++ type of its own. The creation is reported and not followed (ECMA-335 II.9.2 calls such a
    // set of instantiations infinite)
    private static bool ReportsUnboundedExpansion(
        INamedTypeSymbol owner,
        ITypeSymbol bodyType,
        Location origin,
        INamedTypeSymbol? currentStructType,
        Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs,
        Reporter reporter)
    {
        var substituted = StructTypeSubstitution.SubstituteTypeParameters(bodyType, currentStructType, compilation);
        if (!TryGetUserStruct(substituted, out var created) ||
            !IsUnboundedExpansion(owner, created, compilation, usedStructs))
        {
            return false;
        }

        reporter.Fail(
            GSharpDiagnostics.GenericInstantiationDoesNotTerminate,
            origin,
            owner.OriginalDefinition,
            created.OriginalDefinition);
        return true;
    }

    // The other type of a conversion that is emitted from its body (a ref struct's included) is named there
    private static void RegisterConversionTypes(
        INamedTypeSymbol namedStruct,
        INamedTypeSymbol? currentStructType,
        Compilation compilation,
        HashSet<INamedTypeSymbol> usedStructs,
        Reporter reporter)
    {
        foreach (var member in namedStruct.GetMembers())
        {
            if (member is not IMethodSymbol conversion ||
                !(StructConversionEmitter.IsEmittedStructConversion(conversion, compilation) ||
                  StructConversionEmitter.HasRefStructConversionBody(conversion, compilation)))
            {
                continue;
            }

            RegisterUsedStructIfApplicable(conversion.ReturnType, currentStructType, compilation, usedStructs, reporter);
            foreach (var parameter in conversion.Parameters)
            {
                RegisterUsedStructIfApplicable(parameter.Type, currentStructType, compilation, usedStructs, reporter);
            }
        }
    }

    /// <summary>
    /// Topologically sorts referenced structs in the current context so that dependent nested structs are declared
    /// first in C++.
    /// </summary>
    public static ImmutableArray<INamedTypeSymbol> GetTopologicallySortedStructs(ref TranspileContext context)
        => GetTopologicallySortedStructs(context.Query.UsedStructs, context.Query.SemanticModel.Compilation);

    /// <summary>
    /// Topologically sorts referenced structs so that dependent nested structs are declared first in C++: the
    /// structs of the fields, type arguments and conversions, and the structs that the emitted bodies name
    /// (<see cref="StructBodyDependencies"/>), whose constructors those bodies call.
    /// </summary>
    public static ImmutableArray<INamedTypeSymbol> GetTopologicallySortedStructs(
        IEnumerable<INamedTypeSymbol> usedStructs, Compilation compilation)
    {
        // [WHY] CUDA C++ requires full struct definitions in dependency order before value-type usage as fields.
        var structSet = usedStructs as ISet<INamedTypeSymbol> ??
                        new HashSet<INamedTypeSymbol>(usedStructs, SymbolEqualityComparer.Default);
        var state = new SortState(structSet, compilation);
        foreach (var s in structSet)
        {
            Visit(s, state);
        }

        return state.Result.ToImmutable();
    }

    // Adds s to the result after every registered struct it depends on (depth-first post-order)
    private static void Visit(INamedTypeSymbol s, SortState state)
    {
        if (state.Visited.Contains(s) || !state.Visiting.Add(s))
        {
            return;
        }

        foreach (var typeArgument in s.TypeArguments)
        {
            VisitDependency(typeArgument, s, state);
        }

        foreach (var member in StructAbiMembers.Get(s))
        {
            VisitDependency(member.Type, s, state);
        }

        // The other type of a conversion comes first: the conversion functions after the struct use its value, and
        // a ref struct also names it in the conversion members it declares
        foreach (var member in s.GetMembers())
        {
            if (member is not IMethodSymbol
                {
                    MethodKind: MethodKind.Conversion, IsImplicitlyDeclared: false
                } conversion)
            {
                continue;
            }

            VisitDependency(conversion.ReturnType, s, state);
            foreach (var parameter in conversion.Parameters)
            {
                VisitDependency(parameter.Type, s, state);
            }
        }

        // [WHY] A body that creates another struct calls its constructor function, which C++ needs declared first. A
        // cycle of bodies (each constructor creating the other struct) is cut where it closes; the function written
        // first then calls one that is not declared yet
        foreach (var (bodyType, _) in StructBodyDependencies.Get(s, state.Compilation))
        {
            VisitDependency(bodyType, s, state);
        }

        state.Visiting.Remove(s);
        state.Visited.Add(s);
        state.Result.Add(s);
    }

    // [WHY] The owner itself is skipped: visiting it again while it is being visited would return at once anyway.
    private static void VisitDependency(ITypeSymbol type, INamedTypeSymbol owner, SortState state)
    {
        if (TryGetUserStruct(type, out var dep) && !dep.IsEqualTo(owner) && state.StructSet.Contains(dep))
        {
            Visit(dep, state);
        }
    }

    // The structs to sort, the structs done and on the current path, and the sorted result
    private sealed class SortState(ISet<INamedTypeSymbol> structSet, Compilation compilation)
    {
        public ISet<INamedTypeSymbol> StructSet { get; } = structSet;
        public Compilation Compilation { get; } = compilation;
        public HashSet<INamedTypeSymbol> Visited { get; } = new(SymbolEqualityComparer.Default);
        public HashSet<INamedTypeSymbol> Visiting { get; } = new(SymbolEqualityComparer.Default);
        public ImmutableArray<INamedTypeSymbol>.Builder Result { get; } =
            ImmutableArray.CreateBuilder<INamedTypeSymbol>();
    }

    private static bool TryGetUserStruct(ITypeSymbol? typeSymbol, [NotNullWhen(true)] out INamedTypeSymbol? namedStruct)
    {
        // [WHY] Array-like wrappers (T[], Memory<T>, ImmutableArray<T>, ...) reach the device as GSharpArray<T>; only
        // their element type can be a user struct.
        // [WHY] A StackLinq enumerable (StackEnumerable<...>, SelectEnumerator<...>) is a template of StackLinq.cuh on
        // the device, which the `auto` local of an unfused query holds; a definition from its C# fields (a Func as a
        // delegate field) would only fail its layout checks (#1086).
        // [WHY] A Nullable<S> is the template System_Nullable<S> of the prelude, which needs S defined first; Nullable
        // itself is not a user type, so S is what is registered and ordered (#1888), also as the element of an
        // array-like type (S?[], Span<S?>, Memory<S?>)
        var unwrapped = typeSymbol?.UnwrapNullable();
        var structType = unwrapped.TryGetArrayLikeElementType(out var elementType)
            ? elementType.UnwrapNullable()
            : unwrapped;
        if (structType is INamedTypeSymbol candidate && EmittedUserTypes.IsEmittedUserType(candidate) &&
            !StackLinqHelper.IsStackLinqType(candidate))
        {
            namedStruct = candidate;
            return true;
        }

        namedStruct = null;
        return false;
    }
}
