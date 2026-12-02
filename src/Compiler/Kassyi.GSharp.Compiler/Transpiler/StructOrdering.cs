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
        GenericExpansion.IsExpandingCreation(owner, created, compilation,
            method => StructBodyDependencies.IsEmittedBody(method, compilation));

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
    /// (<see cref="StructBodyDependencies"/>), whose constructors those bodies call. It is the structs of
    /// <see cref="GetEmissionGroups(IEnumerable{INamedTypeSymbol}, Compilation)"/> in order.
    /// </summary>
    public static ImmutableArray<INamedTypeSymbol> GetTopologicallySortedStructs(
        IEnumerable<INamedTypeSymbol> usedStructs, Compilation compilation)
    {
        var sorted = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
        foreach (var group in GetEmissionGroups(usedStructs, compilation))
        {
            sorted.AddRange(group.Structs);
        }

        return sorted.ToImmutable();
    }

    /// <summary>The emission groups of the structs registered in the current context.</summary>
    public static ImmutableArray<StructEmissionGroup> GetEmissionGroups(ref TranspileContext context)
        => GetEmissionGroups(context.Query.UsedStructs, context.Query.SemanticModel.Compilation);

    /// <summary>
    /// Groups the registered structs for emission, dependencies first. A struct that no other struct depends on
    /// through a cycle is a group of its own, emitted whole as before. Structs that depend on each other through a cycle
    /// (a getter of one creating the other and the reverse) are one group that
    /// <see cref="StructEmissionGroup.DefersBodies"/>: C++ needs each type declared before a body names it and each body
    /// after every definition, so the group is written as forward declarations, definitions with the bodies only
    /// declared, then the bodies.
    /// </summary>
    /// <remarks>
    /// The groups are the strongly connected components of the graph of all dependencies (fields, type arguments,
    /// conversions, emitted bodies), found without recursion (Tarjan), in the order of the old depth-first sort for
    /// structs outside a cycle. Inside a group the structs follow the edges that need the complete type (fields and
    /// type arguments), which C# keeps free of cycles.
    /// </remarks>
    public static ImmutableArray<StructEmissionGroup> GetEmissionGroups(
        IEnumerable<INamedTypeSymbol> usedStructs, Compilation compilation)
    {
        // [WHY] CUDA C++ requires full struct definitions in dependency order before value-type usage as fields.
        var structSet = usedStructs as ISet<INamedTypeSymbol> ??
                        new HashSet<INamedTypeSymbol>(usedStructs, SymbolEqualityComparer.Default);
        var tarjan = new ComponentSearch(structSet, compilation);
        foreach (var s in structSet)
        {
            tarjan.Visit(s);
        }

        return tarjan.Groups.ToImmutable();
    }

    // The registered structs that s depends on, in the order the old sort visited them. fullTypeOnly keeps the edges
    // that need the complete type of the other struct (fields and type arguments)
    private static List<INamedTypeSymbol> GetDependencies(INamedTypeSymbol s, ISet<INamedTypeSymbol> structSet,
        Compilation compilation, bool fullTypeOnly)
    {
        var dependencies = new List<INamedTypeSymbol>();
        foreach (var typeArgument in s.TypeArguments)
        {
            AddDependency(typeArgument, s, structSet, dependencies);
        }

        foreach (var member in StructAbiMembers.Get(s))
        {
            AddDependency(member.Type, s, structSet, dependencies);
        }

        if (fullTypeOnly)
        {
            return dependencies;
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

            AddDependency(conversion.ReturnType, s, structSet, dependencies);
            foreach (var parameter in conversion.Parameters)
            {
                AddDependency(parameter.Type, s, structSet, dependencies);
            }
        }

        // [WHY] A body that creates another struct calls its constructor function, which C++ needs declared first
        foreach (var (bodyType, _) in StructBodyDependencies.Get(s, compilation))
        {
            AddDependency(bodyType, s, structSet, dependencies);
        }

        return dependencies;
    }

    // [WHY] The owner itself is skipped: it depends on itself in no useful way
    private static void AddDependency(ITypeSymbol type, INamedTypeSymbol owner, ISet<INamedTypeSymbol> structSet,
        List<INamedTypeSymbol> dependencies)
    {
        if (TryGetUserStruct(type, out var dep) && !dep.IsEqualTo(owner) && structSet.Contains(dep))
        {
            dependencies.Add(dep);
        }
    }

    // Tarjan's strongly connected components with an explicit stack, so that the depth of the struct graph does not
    // matter. A component is complete after every component it depends on, which is the emission order
    private sealed class ComponentSearch(ISet<INamedTypeSymbol> structSet, Compilation compilation)
    {
        private readonly Dictionary<INamedTypeSymbol, int> _index = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<INamedTypeSymbol, int> _lowLink = new(SymbolEqualityComparer.Default);
        private readonly HashSet<INamedTypeSymbol> _onStack = new(SymbolEqualityComparer.Default);
        private readonly Stack<INamedTypeSymbol> _stack = new();

        public ImmutableArray<StructEmissionGroup>.Builder Groups { get; } =
            ImmutableArray.CreateBuilder<StructEmissionGroup>();

        public void Visit(INamedTypeSymbol root)
        {
            if (_index.ContainsKey(root))
            {
                return;
            }

            var work = new Stack<(INamedTypeSymbol Struct, List<INamedTypeSymbol> Edges, int Next)>();
            Enter(root, work);
            while (work.Count > 0)
            {
                var (current, edges, next) = work.Pop();
                if (next < edges.Count)
                {
                    work.Push((current, edges, next + 1));
                    var dependency = edges[next];
                    if (!_index.ContainsKey(dependency))
                    {
                        Enter(dependency, work);
                    }
                    else if (_onStack.Contains(dependency))
                    {
                        _lowLink[current] = Math.Min(_lowLink[current], _index[dependency]);
                    }

                    continue;
                }

                if (_lowLink[current] == _index[current])
                {
                    Groups.Add(CompleteComponent(current));
                }

                if (work.Count > 0)
                {
                    var parent = work.Peek().Struct;
                    _lowLink[parent] = Math.Min(_lowLink[parent], _lowLink[current]);
                }
            }
        }

        private void Enter(INamedTypeSymbol s, Stack<(INamedTypeSymbol, List<INamedTypeSymbol>, int)> work)
        {
            _index[s] = _index.Count;
            _lowLink[s] = _index[s];
            _stack.Push(s);
            _onStack.Add(s);
            work.Push((s, GetDependencies(s, structSet, compilation, fullTypeOnly: false), 0));
        }

        private StructEmissionGroup CompleteComponent(INamedTypeSymbol head)
        {
            var members = new List<INamedTypeSymbol>();
            INamedTypeSymbol member;
            do
            {
                member = _stack.Pop();
                _onStack.Remove(member);
                members.Add(member);
            }
            while (!member.IsEqualTo(head));

            if (members.Count == 1)
            {
                return new StructEmissionGroup([head], DefersBodies: false);
            }

            return new StructEmissionGroup(OrderByCompleteTypes(members), DefersBodies: true);
        }

        // The structs of a cycle ordered by the edges that need a complete type (depth-first post-order)
        private ImmutableArray<INamedTypeSymbol> OrderByCompleteTypes(List<INamedTypeSymbol> members)
        {
            var group = new HashSet<INamedTypeSymbol>(members, SymbolEqualityComparer.Default);
            var ordered = ImmutableArray.CreateBuilder<INamedTypeSymbol>(members.Count);
            var done = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            // Members come off the Tarjan stack last-entered first; the order of entry is the old visit order
            members.Reverse();
            foreach (var start in members)
            {
                if (done.Contains(start))
                {
                    continue;
                }

                var work = new Stack<(INamedTypeSymbol Struct, List<INamedTypeSymbol> Edges, int Next)>();
                done.Add(start);
                work.Push((start, GetDependencies(start, group, compilation, fullTypeOnly: true), 0));
                while (work.Count > 0)
                {
                    var (current, edges, next) = work.Pop();
                    if (next < edges.Count)
                    {
                        work.Push((current, edges, next + 1));
                        if (done.Add(edges[next]))
                        {
                            work.Push((edges[next], GetDependencies(edges[next], group, compilation, fullTypeOnly: true), 0));
                        }

                        continue;
                    }

                    ordered.Add(current);
                }
            }

            return ordered.MoveToImmutable();
        }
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
