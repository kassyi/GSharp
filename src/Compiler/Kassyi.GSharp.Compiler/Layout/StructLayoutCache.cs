namespace Kassyi.GSharp.Compiler.Layout;

/// <summary>
/// The layout of each struct, computed once per dialect and kept as long as the struct's symbol: a layout asks for the
/// layout of every struct it holds, and the validation and the transfer class ask again, so without the table the work
/// grows with the number of paths into a struct (twice per level of nesting), not with the number of structs.
/// </summary>
/// <remarks>
/// The symbols of a compilation go away with it, so a result never outlives the code it was computed from, as with the
/// name tables of <c>GlobalCppNames</c>. Only a result that the walk reached without meeting a struct already on its
/// path is kept (<see cref="StructPath.CutCount"/>): a struct that holds itself (CS0523) has a layout that depends on
/// where the walk started, and must come out as it did without the table.
/// </remarks>
internal static class StructLayoutCache
{
    private static readonly ConditionalWeakTable<INamedTypeSymbol, DialectEntries<StructLayoutInfo>> s_layouts = new();
    private static readonly ConditionalWeakTable<INamedTypeSymbol, DialectEntries<CachedStructPlan>> s_plans = new();
    private static readonly ConditionalWeakTable<INamedTypeSymbol, StrongBox<HostLayout>> s_hostLayouts = new();
    private static readonly ConditionalWeakTable<IAssemblySymbol, ConstructionTables> s_constructions = new();

    /// <summary>The layout kept for <paramref name="structType"/> under <paramref name="dialect"/>, if any.</summary>
    public static bool TryGet(INamedTypeSymbol structType, ITranspilerDialect dialect, out StructLayoutInfo layout)
    {
        layout = default;
        if (s_layouts.TryGetValue(structType, out var entries) && entries.TryGet(dialect.Name, out layout))
        {
            return true;
        }

        if (!TryGetConstructions(structType, out var constructions))
        {
            return false;
        }

        var layouts = constructions.Layouts;
        DialectEntries<StructLayoutInfo>? byValue;
        lock (layouts)
        {
            if (!layouts.TryGetValue(structType, out byValue))
            {
                return false;
            }
        }

        return byValue.TryGet(dialect.Name, out layout);
    }

    /// <summary>Keeps <paramref name="layout"/>; a second result for the same struct and dialect is equal.</summary>
    public static void Add(INamedTypeSymbol structType, ITranspilerDialect dialect, StructLayoutInfo layout)
    {
        s_layouts.GetValue(structType, static _ => new DialectEntries<StructLayoutInfo>()).Set(dialect.Name, layout);
        if (TryGetConstructions(structType, out var constructions))
        {
            var layouts = constructions.Layouts;
            DialectEntries<StructLayoutInfo>? byValue;
            lock (layouts)
            {
                if (!layouts.TryGetValue(structType, out byValue))
                {
                    byValue = new DialectEntries<StructLayoutInfo>();
                    layouts.Add(structType, byValue);
                }
            }

            byValue.Set(dialect.Name, layout);
        }
    }

    // [WHY] Roslyn builds a new symbol for every use of a construction, so the same construction reached by two members
    // (G<Node> in A and in B) is two symbols and the table above misses on the second. Held by a chain of constructions
    // each twice, that is the exponential growth that the table is there to prevent; a construction is therefore also
    // found by value. The tables belong to the source assembly that the construction is made of, and are collected
    // with it: an assembly of metadata (corlib) is shared by the compilations that an editor replaces one after the
    // other, so a table kept there for ValueTuple<Node, int> would hold every earlier compilation of Node.
    private static bool TryGetConstructions(INamedTypeSymbol structType,
        [NotNullWhen(true)] out ConstructionTables? constructions)
    {
        constructions = null;
        if (ReferenceEquals(structType, structType.OriginalDefinition))
        {
            return false;
        }

        var owner = FindOwner(structType);
        if (owner is null)
        {
            return false;
        }

        constructions = s_constructions.GetValue(owner, static _ => new ConstructionTables());
        return true;
    }

    // The source assembly of the types that make up the construction; the assembly of the definition when none is
    // from source (such a construction holds symbols of metadata only); null when the types come from more than one
    // source assembly, since a table kept under either would hold symbols of the other past its own life
    private static IAssemblySymbol? FindOwner(INamedTypeSymbol structType)
    {
        IAssemblySymbol? owner = null;
        if (!TryCollectSourceAssembly(structType, ref owner))
        {
            return null;
        }

        return owner ?? structType.OriginalDefinition.ContainingAssembly;
    }

    private static bool TryCollectSourceAssembly(ITypeSymbol type, ref IAssemblySymbol? owner)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return TryCollectSourceAssembly(array.ElementType, ref owner);
            case IPointerTypeSymbol pointer:
                return TryCollectSourceAssembly(pointer.PointedAtType, ref owner);
        }

        var definition = type.OriginalDefinition;
        if (definition.ContainingAssembly is { } assembly && IsInSource(definition))
        {
            if (owner is not null && !SymbolEqualityComparer.Default.Equals(owner, assembly))
            {
                return false;
            }

            owner = assembly;
        }

        if (type is INamedTypeSymbol named)
        {
            // The type arguments of the outer types (Outer<S>.Mid.Inner) are not arguments of the nested type itself
            if (named.ContainingType is { } outer && !TryCollectSourceAssembly(outer, ref owner))
            {
                return false;
            }

            foreach (var argument in named.TypeArguments)
            {
                if (!TryCollectSourceAssembly(argument, ref owner))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsInSource(ISymbol symbol)
    {
        foreach (var location in symbol.Locations)
        {
            if (location.IsInSource)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class ConstructionTables
    {
        public Dictionary<INamedTypeSymbol, DialectEntries<StructLayoutInfo>> Layouts { get; } =
            new(SymbolEqualityComparer.Default);

        public Dictionary<INamedTypeSymbol, HostLayout> Hosts { get; } = new(SymbolEqualityComparer.Default);
    }

    /// <summary>
    /// The transfer plan kept for <paramref name="structType"/> under <paramref name="dialect"/>, if there is one. It is
    /// found by the symbol itself, not by an equal one: a plan is also kept per call of the planner, by value.
    /// </summary>
    public static bool TryGetPlan(INamedTypeSymbol structType, ITranspilerDialect dialect,
        [NotNullWhen(true)] out CachedStructPlan? plan)
    {
        plan = null;
        return s_plans.TryGetValue(structType, out var entries) && entries.TryGet(dialect.Name, out plan);
    }

    /// <summary>Keeps <paramref name="plan"/>; a second plan for the same struct and dialect is equal.</summary>
    public static void AddPlan(INamedTypeSymbol structType, ITranspilerDialect dialect, CachedStructPlan plan) =>
        s_plans.GetValue(structType, static _ => new DialectEntries<CachedStructPlan>()).Set(dialect.Name, plan);

    /// <summary>The host layout kept for <paramref name="structType"/>, if any (it has no dialect).</summary>
    public static bool TryGetHost(INamedTypeSymbol structType, out HostLayout layout)
    {
        if (s_hostLayouts.TryGetValue(structType, out var box))
        {
            layout = box.Value;
            return true;
        }

        if (TryGetConstructions(structType, out var constructions))
        {
            var hosts = constructions.Hosts;
            lock (hosts)
            {
                return hosts.TryGetValue(structType, out layout);
            }
        }

        layout = default;
        return false;
    }

    /// <summary>Keeps the host layout of <paramref name="structType"/>.</summary>
    public static void AddHost(INamedTypeSymbol structType, HostLayout layout)
    {
        s_hostLayouts.GetValue(structType, _ => new StrongBox<HostLayout>(layout));
        if (TryGetConstructions(structType, out var constructions))
        {
            var hosts = constructions.Hosts;
            lock (hosts)
            {
                hosts[structType] = layout;
            }
        }
    }

    // The dialects that ask are few (CUDA and C++), so a list under a lock is enough; two threads that compute the same
    // layout at once store the same value
    private sealed class DialectEntries<T>
    {
        private readonly List<(string Dialect, T Value)> _entries = [];

        public bool TryGet(string dialect, [MaybeNullWhen(false)] out T value)
        {
            lock (_entries)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Dialect == dialect)
                    {
                        value = entry.Value;
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }

        public void Set(string dialect, T value)
        {
            lock (_entries)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Dialect == dialect)
                    {
                        return;
                    }
                }

                _entries.Add((dialect, value));
            }
        }
    }
}
