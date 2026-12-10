namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The memories that refer to each other through a field made to refer to other memory (FieldAttachment), joined
/// into disjoint groups whose members always hold the same variance.
/// </summary>
internal static class MemoryAliasGroups
{
    /// <summary>The groups that overlap joined, each of two memories or more.</summary>
    public static int[][] Join(List<HashSet<int>> groups)
    {
        var parent = new Dictionary<int, int>();
        foreach (var group in groups)
        {
            var first = -1;
            foreach (var memory in group)
            {
                var root = Find(parent, memory);
                if (first < 0)
                {
                    first = root;
                }
                else if (root != first)
                {
                    parent[root] = first;
                }
            }
        }

        var members = new Dictionary<int, List<int>>();
        foreach (var memory in parent.Keys)
        {
            var root = Find(parent, memory);
            if (!members.TryGetValue(root, out var list))
            {
                list = [];
                members.Add(root, list);
            }

            list.Add(memory);
        }

        var joined = new List<int[]>();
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

    private static int Find(Dictionary<int, int> parent, int memory)
    {
        if (!parent.TryGetValue(memory, out var next))
        {
            parent.Add(memory, memory);
            return memory;
        }

        while (next != memory)
        {
            memory = next;
            next = parent[memory];
        }

        return memory;
    }
}
