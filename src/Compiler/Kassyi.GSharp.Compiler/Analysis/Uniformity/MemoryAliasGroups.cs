namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The memories that refer to each other through a field made to refer to other memory (FieldAttachment), joined
/// into disjoint groups whose members always hold the same variance.
/// </summary>
internal static class MemoryAliasGroups
{
    /// <summary>The groups that overlap joined, each of two memories or more.</summary>
    public static int[][] Join(ImmutableArray<HashSet<int>>.Builder groups)
    {
        var parent = new Dictionary<int, int>();
        var size = new Dictionary<int, int>();
        Unite(groups, parent, size);
        return Components(parent, size);
    }

    // Joins the sets of the members of each group
    private static void Unite(ImmutableArray<HashSet<int>>.Builder groups, Dictionary<int, int> parent,
        Dictionary<int, int> size)
    {
        foreach (var group in groups)
        {
            var first = -1;
            foreach (var memory in group)
            {
                var root = Find(parent, size, memory);
                if (first < 0)
                {
                    first = root;
                }
                else if (root != first)
                {
                    first = Union(parent, size, first, root);
                }
            }
        }
    }

    // The joined sets of two memories or more
    private static int[][] Components(Dictionary<int, int> parent, Dictionary<int, int> size)
    {
        var members = new Dictionary<int, ImmutableArray<int>.Builder>();
        foreach (var memory in parent.Keys)
        {
            var root = Find(parent, size, memory);
            if (!members.TryGetValue(root, out var list))
            {
                list = ImmutableArray.CreateBuilder<int>();
                members.Add(root, list);
            }

            list.Add(memory);
        }

        var joined = ImmutableArray.CreateBuilder<int[]>();
        foreach (var list in members.Values)
        {
            if (list.Count > 1)
            {
                joined.Add(list.ToArray());
            }
        }

        return joined.ToArray();
    }

    /// <summary>Gives each member of a group what any member holds in <paramref name="state"/>.</summary>
    public static void Merge(int[][] groups, ThreadVariance[] state)
    {
        foreach (var group in groups)
        {
            var variance = ThreadVariance.Uniform;
            foreach (var memory in group)
            {
                variance |= state[memory];
            }

            foreach (var memory in group)
            {
                state[memory] = variance;
            }
        }
    }

    // The root of a memory's set, with the path to it compressed (a memory met for the first time is its own set)
    private static int Find(Dictionary<int, int> parent, Dictionary<int, int> size, int memory)
    {
        if (!parent.TryGetValue(memory, out var root))
        {
            parent.Add(memory, memory);
            size.Add(memory, 1);
            return memory;
        }

        while (parent[root] != root)
        {
            root = parent[root];
        }

        while (memory != root)
        {
            var next = parent[memory];
            parent[memory] = root;
            memory = next;
        }

        return root;
    }

    // Joins two roots by size, the smaller under the larger, and returns the root of the joined set
    private static int Union(Dictionary<int, int> parent, Dictionary<int, int> size, int first, int second)
    {
        if (size[first] < size[second])
        {
            (first, second) = (second, first);
        }

        parent[second] = first;
        size[first] += size[second];
        return first;
    }
}
