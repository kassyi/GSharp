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
    private static readonly ConditionalWeakTable<INamedTypeSymbol, DialectEntries> s_layouts = new();
    private static readonly ConditionalWeakTable<INamedTypeSymbol, StrongBox<HostLayout>> s_hostLayouts = new();

    /// <summary>The layout kept for <paramref name="structType"/> under <paramref name="dialect"/>, if there is one.</summary>
    public static bool TryGet(INamedTypeSymbol structType, ITranspilerDialect dialect, out StructLayoutInfo layout)
    {
        layout = default;
        return s_layouts.TryGetValue(structType, out var entries) && entries.TryGet(dialect.Name, out layout);
    }

    /// <summary>Keeps <paramref name="layout"/>; a second result for the same struct and dialect is the same value.</summary>
    public static void Add(INamedTypeSymbol structType, ITranspilerDialect dialect, StructLayoutInfo layout) =>
        s_layouts.GetValue(structType, static _ => new DialectEntries()).Set(dialect.Name, layout);

    /// <summary>The host layout kept for <paramref name="structType"/>, if there is one; it does not depend on the dialect.</summary>
    public static bool TryGetHost(INamedTypeSymbol structType, out HostLayout layout)
    {
        if (s_hostLayouts.TryGetValue(structType, out var box))
        {
            layout = box.Value;
            return true;
        }

        layout = default;
        return false;
    }

    /// <summary>Keeps the host layout of <paramref name="structType"/>.</summary>
    public static void AddHost(INamedTypeSymbol structType, HostLayout layout) =>
        s_hostLayouts.GetValue(structType, _ => new StrongBox<HostLayout>(layout));

    // The dialects that ask are few (CUDA and C++), so a list under a lock is enough; two threads that compute the same
    // layout at once store the same value
    private sealed class DialectEntries
    {
        private readonly List<(string Dialect, StructLayoutInfo Layout)> _entries = [];

        public bool TryGet(string dialect, out StructLayoutInfo layout)
        {
            lock (_entries)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Dialect == dialect)
                    {
                        layout = entry.Layout;
                        return true;
                    }
                }
            }

            layout = default;
            return false;
        }

        public void Set(string dialect, StructLayoutInfo layout)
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

                _entries.Add((dialect, layout));
            }
        }
    }
}
