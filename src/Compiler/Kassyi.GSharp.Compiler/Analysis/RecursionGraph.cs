namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The call graph of one compilation over constructed methods and its strongly connected components, found once
/// (Tarjan, with an explicit stack so that a chain of any length does not use up the stack of the compiler): a method
/// can call itself when it is in a component of two or more methods, or calls itself directly.
/// </summary>
/// <remarks>
/// <para>
/// A walk starts at the method that is asked about and settles every method it reaches; the answer of a settled method
/// never changes (all that it reaches is settled with it), so each method is expanded once however many ask. The edges
/// are the callees of <see cref="RecursionCycles"/>. A call that makes a new construction at every turn of a cycle of type
/// arguments (<see cref="GenericExpansion.GetExpandingCallees"/>) is not followed: it is an edge to the first method of
/// the walk's path that is a construction of the same definition, which closes the cycle of the definitions on it.
/// </para>
/// </remarks>
internal sealed class RecursionGraph(Compilation compilation, Func<IMethodSymbol, ImmutableArray<IMethodSymbol>> getCallees)
{
    private readonly object _gate = new();
    private readonly Dictionary<IMethodSymbol, Node> _nodes = new(SymbolEqualityComparer.Default);
    private int _nextNumber;

    /// <summary>Whether <paramref name="method"/> can reach itself through the calls of its body.</summary>
    public bool IsRecursive(IMethodSymbol method)
    {
        lock (_gate)
        {
            return Settle(method).Recursive;
        }
    }

    /// <summary>
    /// The methods that <paramref name="start"/> reaches (itself first), in the order of a breadth-first walk, each with
    /// whether it can call itself.
    /// </summary>
    public List<(IMethodSymbol Method, bool Recursive)> Reach(IMethodSymbol start)
    {
        lock (_gate)
        {
            var root = Settle(start);
            var reached = new List<(IMethodSymbol, bool)>();
            var visited = new HashSet<Node> { root };
            var pending = new Queue<Node>();
            pending.Enqueue(root);
            while (pending.Count > 0)
            {
                var node = pending.Dequeue();
                reached.Add((node.Method, node.Recursive));
                foreach (var next in node.Successors)
                {
                    if (visited.Add(next))
                    {
                        pending.Enqueue(next);
                    }
                }
            }

            return reached;
        }
    }

    private Node Settle(IMethodSymbol method)
    {
        try
        {
            var root = GetNode(method);
            if (!root.Settled)
            {
                Walk(root);
            }

            return root;
        }
        catch (Exception)
        {
            // [WHY] A walk stopped half way leaves methods on the stack without an answer; later questions would read
            // that state as finished, so it is dropped and the next question starts afresh
            _nodes.Clear();
            _nextNumber = 0;
            throw;
        }
    }

    private Node GetNode(IMethodSymbol method)
    {
        if (!_nodes.TryGetValue(method, out var node))
        {
            node = new Node(method);
            _nodes.Add(method, node);
        }

        return node;
    }

    private void Walk(Node root)
    {
        var frames = new Stack<Frame>();
        var component = new Stack<Node>();
        var path = new Dictionary<IMethodSymbol, PathEntry>(SymbolEqualityComparer.Default);
        Enter(root, frames, component, path);
        while (frames.Count > 0)
        {
            var frame = frames.Pop();
            var node = frame.Node;
            if (frame.Next < node.Callees.Length)
            {
                frames.Push(new Frame(node, frame.Next + 1));
                var target = GetTarget(node, node.Callees[frame.Next], path);
                node.Successors.Add(target);
                if (target == node)
                {
                    node.CallsItself = true;
                }

                if (target.Number < 0)
                {
                    Enter(target, frames, component, path);
                }
                else if (target.OnStack)
                {
                    node.Low = Math.Min(node.Low, target.Number);
                }

                continue;
            }

            Leave(node, path);
            if (frames.Count > 0)
            {
                var parent = frames.Peek().Node;
                parent.Low = Math.Min(parent.Low, node.Low);
            }

            if (node.Low == node.Number)
            {
                SettleComponent(node, component);
            }
        }
    }

    private void Enter(Node node, Stack<Frame> frames, Stack<Node> component,
        Dictionary<IMethodSymbol, PathEntry> path)
    {
        node.Number = node.Low = _nextNumber++;
        node.OnStack = true;
        node.Callees = getCallees(node.Method);
        node.Successors = new List<Node>(node.Callees.Length);
        component.Push(node);
        frames.Push(new Frame(node, 0));

        // Only a definition with type parameters can be on a cycle that makes a new construction at every turn
        var definition = GenericExpansion.GetCanonicalDefinition(node.Method);
        if (definition.IsGenericMethod || definition.ContainingType is { IsGenericType: true })
        {
            node.Definition = definition;
            node.Expanding = GenericExpansion.GetExpandingCallees(definition, compilation);
            path[definition] = path.TryGetValue(definition, out var entry)
                ? entry with { Count = entry.Count + 1 }
                : new PathEntry(node, 1);
        }
    }

    private static void Leave(Node node, Dictionary<IMethodSymbol, PathEntry> path)
    {
        if (node.Definition is not { } definition)
        {
            return;
        }

        var entry = path[definition];
        if (entry.Count == 1)
        {
            path.Remove(definition);
        }
        else
        {
            path[definition] = entry with { Count = entry.Count - 1 };
        }
    }

    // The node an edge of the walk goes to: the callee, or for a call that makes a new construction at every turn of a
    // cycle of type arguments, the first method of the path that is a construction of the same definition
    private Node GetTarget(Node caller, IMethodSymbol callee, Dictionary<IMethodSymbol, PathEntry> path)
    {
        if (caller.Expanding.Length > 0)
        {
            var definition = GenericExpansion.GetCanonicalDefinition(callee);
            if (path.TryGetValue(definition, out var entry) && Contains(caller.Expanding, definition))
            {
                return entry.First;
            }
        }

        return GetNode(callee);
    }

    private static bool Contains(ImmutableArray<IMethodSymbol> methods, IMethodSymbol method)
    {
        foreach (var candidate in methods)
        {
            if (candidate.IsEqualTo(method))
            {
                return true;
            }
        }

        return false;
    }

    private static void SettleComponent(Node top, Stack<Node> component)
    {
        var members = new List<Node>();
        Node member;
        do
        {
            member = component.Pop();
            member.OnStack = false;
            members.Add(member);
        }
        while (member != top);

        var recursive = members.Count > 1 || top.CallsItself;
        foreach (var settled in members)
        {
            settled.Recursive = recursive;
            settled.Settled = true;
        }
    }

    private readonly record struct Frame(Node Node, int Next);

    private readonly record struct PathEntry(Node First, int Count);

    private sealed class Node(IMethodSymbol method)
    {
        public IMethodSymbol Method { get; } = method;

        public int Number { get; set; } = -1;

        public int Low { get; set; }

        public bool OnStack { get; set; }

        public bool Settled { get; set; }

        public bool Recursive { get; set; }

        public bool CallsItself { get; set; }

        public ImmutableArray<IMethodSymbol> Callees { get; set; } = ImmutableArray<IMethodSymbol>.Empty;

        public ImmutableArray<IMethodSymbol> Expanding { get; set; } = ImmutableArray<IMethodSymbol>.Empty;

        public IMethodSymbol? Definition { get; set; }

        public List<Node> Successors { get; set; } = [];
    }
}
