namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Finds the device functions, struct members and local functions that can call themselves: the ones whose first
/// statement checks the stack (<c>__gsharp_ensure_stack</c>), so that a recursion that runs out of stack fails with
/// <see cref="InsufficientExecutionStackException"/> where C# fails with <c>StackOverflowException</c>.
/// </summary>
/// <remarks>
/// <para>
/// The vertices are the methods as constructed (<c>Walker.Run&lt;S&gt;</c>, not <c>Walker.Run&lt;T&gt;</c>), as
/// <see cref="TypeArgumentMap"/> reads their bodies: the call <c>step.Next(n)</c> of <c>T : IStep</c> has no body of its
/// own and ends the walk of the definition, while that of <c>S</c> reaches <c>S.Next</c>, which calls back. The edges
/// are the ones of <see cref="DirectCallees"/>, as <see cref="SuspensionAnalysis.ReachesRecursion"/> walks them, except
/// that a function of another assembly has none: it cannot call back into this assembly. A cycle of type arguments
/// that makes a new construction at every turn (<see cref="CallPathStep.StopsPolymorphicRecursion"/>) is a cycle of the
/// definitions on it.
/// </para>
/// <para>
/// A function that makes an indirect call (<c>delegate*</c>) is taken as recursive: the call can reach any function whose
/// address is taken, and every cycle through such a call passes it.
/// </para>
/// </remarks>
internal static class RecursionCycles
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_recursive = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, ImmutableArray<IMethodSymbol>> s_callees = new();

    /// <summary>
    /// Whether <paramref name="method"/> (a device function, a member of a struct that is emitted, a constructor, an
    /// accessor or an operator) can reach itself through the calls of its body, directly or through other methods.
    /// </summary>
    public static bool IsRecursive(IMethodSymbol method, Compilation compilation)
    {
        var start = SuspensionAnalysis.ToCanonicalDefinitionPart(method.GetConstructedReducedFrom() ?? method);
        var answers = s_recursive.For(compilation);
        if (!answers.TryGetValue(start, out var recursive))
        {
            recursive = Find(start, compilation);
            answers.TryAdd(start, recursive);
        }

        return recursive;
    }

    /// <summary>
    /// Whether <paramref name="body"/> declares a local function that calls itself, directly or through other local
    /// functions (<see cref="SuspensionAnalysis.IsRecursiveLocalFunction"/>).
    /// </summary>
    public static bool HasRecursiveLocalFunction(SyntaxNode body, SemanticModel model) =>
        RemovedCalls.DescendantNodesThatRun(body, model)
            .AsStackEnumerable()
            .OfType<LocalFunctionStatementSyntax>()
            .Any(model, static (function, state) => SuspensionAnalysis.IsRecursiveLocalFunction(function, state));

    /// <summary>
    /// The functions that <paramref name="kernel"/> reaches and that can call themselves, as
    /// <c>Name at File.cu.cs(line,column); ...</c> (the first four, then <c>and N more</c>), or null when it reaches none.
    /// A device function of another assembly has no body here and is not looked into.
    /// </summary>
    public static string? Describe(IMethodSymbol kernel, Compilation compilation)
    {
        var start = SuspensionAnalysis.ToCanonicalDefinitionPart(kernel.GetConstructedReducedFrom() ?? kernel);
        var found = new List<IMethodSymbol>();
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default) { start };
        var pending = new Queue<CallPathStep>();
        pending.Enqueue(new CallPathStep(start, caller: null));
        while (pending.Count > 0)
        {
            var step = pending.Dequeue();
            var method = step.Function;
            if (!method.IsEqualTo(start) && IsRecursive(method, compilation))
            {
                found.Add(method);
            }

            AddRecursiveLocalFunctions(method, compilation, found);
            foreach (var callee in GetCallees(method, compilation))
            {
                // A call that makes a new construction at every turn of a cycle of type arguments ends the walk
                if (!CallPathStep.StopsPolymorphicRecursion(callee, step, compilation) && visited.Add(callee))
                {
                    pending.Enqueue(new CallPathStep(callee, step));
                }
            }
        }

        if (found.Count == 0)
        {
            return null;
        }

        const int Shown = 4;
        using var writer = new SourceWriter();
        for (var i = 0; i < found.Count && i < Shown; i++)
        {
            var function = found[i];
            writer.AppendIf(i > 0, "; ");
            var name = function.MethodKind == MethodKind.Constructor ? function.ContainingType.Name : function.Name;
            var place = function.Locations.IsDefaultOrEmpty ? Location.None : function.Locations[0];
            writer.Append($"{name} at {SourcePlace.Format(place)}");
        }

        writer.AppendIf(found.Count > Shown, $"; and {found.Count - Shown} more");
        return writer.ToString();
    }

    // The local functions of the body of method that call themselves
    private static void AddRecursiveLocalFunctions(IMethodSymbol method, Compilation compilation,
        List<IMethodSymbol> found)
    {
        if (!SuspensionAnalysis.TryGetReachableBodies(method, alsoKernels: true, compilation, out var bodies))
        {
            return;
        }

        foreach (var body in bodies)
        {
            if (!compilation.ContainsSyntaxTree(body.SyntaxTree))
            {
                continue;
            }

            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            foreach (var node in RemovedCalls.DescendantNodesThatRun(body, model))
            {
                if (node is LocalFunctionStatementSyntax function &&
                    SuspensionAnalysis.IsRecursiveLocalFunction(function, model) &&
                    model.GetDeclaredSymbol<IMethodSymbol>(function) is { } symbol)
                {
                    found.Add(symbol);
                }
            }
        }
    }

    // A walk from start for a path that comes back to it. visited keeps a method once: a method that is not start and
    // has been walked without finding start finds it by no other path either
    private static bool Find(IMethodSymbol start, Compilation compilation)
    {
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default) { start };
        var path = new List<IMethodSymbol> { start };
        var next = new List<int> { 0 };
        while (path.Count > 0)
        {
            var current = path[path.Count - 1];
            var callees = GetCallees(current, compilation);
            var index = next[next.Count - 1];
            if (index >= callees.Length)
            {
                path.RemoveAt(path.Count - 1);
                next.RemoveAt(next.Count - 1);
                continue;
            }

            next[next.Count - 1] = index + 1;
            var callee = callees[index];
            if (callee.IsEqualTo(start))
            {
                return true;
            }

            // A call that makes a new construction at every turn of a cycle of type arguments is not followed: the walk
            // would build a larger type each time and never end. It closes a cycle only when start is on it
            if (RepeatsPolymorphicCycle(path, callee, compilation, out var startOnCycle))
            {
                if (startOnCycle)
                {
                    return true;
                }

                continue;
            }

            if (visited.Add(callee))
            {
                path.Add(callee);
                next.Add(0);
            }
        }

        return false;
    }

    // Whether callee, called by the last method of path, makes a new construction of a definition on the path at every
    // turn of a cycle of type arguments (CallPathStep.StopsPolymorphicRecursion). startOnCycle tells whether the start of
    // the path (its first method) is on that cycle: the cycle holds the methods from the first one of the definition of
    // callee, so it holds the start only when that one is the start
    private static bool RepeatsPolymorphicCycle(List<IMethodSymbol> path, IMethodSymbol callee, Compilation compilation,
        out bool startOnCycle)
    {
        startOnCycle = false;
        var caller = new CallPathStep(path[0], caller: null);
        for (var i = 1; i < path.Count; i++)
        {
            caller = new CallPathStep(path[i], caller);
        }

        if (!CallPathStep.StopsPolymorphicRecursion(callee, caller, compilation))
        {
            return false;
        }

        startOnCycle = GenericExpansion.GetCanonicalDefinition(path[0])
            .IsEqualTo(GenericExpansion.GetCanonicalDefinition(callee));
        return true;
    }

    private static ImmutableArray<IMethodSymbol> GetCallees(IMethodSymbol method, Compilation compilation)
    {
        var answers = s_callees.For(compilation);
        if (!answers.TryGetValue(method, out var callees))
        {
            callees = FindCallees(method, compilation);
            answers.TryAdd(method, callees);
        }

        return callees;
    }

    private static ImmutableArray<IMethodSymbol> FindCallees(IMethodSymbol method, Compilation compilation)
    {
        // A function of another assembly has no body here, and what it calls cannot call back
        if (!SuspensionAnalysis.TryGetReachableBodies(method, alsoKernels: true, compilation, out var bodies))
        {
            return ImmutableArray<IMethodSymbol>.Empty;
        }

        var callees = ImmutableArray.CreateBuilder<IMethodSymbol>();
        foreach (var site in DirectCallees.Of(bodies, TypeArgumentMap.Of(method), compilation))
        {
            var callee = SuspensionAnalysis.ToCanonicalDefinitionPart(site.Callee.GetConstructedReducedFrom() ?? site.Callee);
            var definition = DeviceFunctionEffects.GetDefinition(callee);
            if (callee.MethodKind != MethodKind.LocalFunction &&
                !DeviceFunctionBodies.IsDefaultStructConstructor(definition) &&
                !SuspensionAnalysis.IsAutoPropertyAccessor(definition) &&
                !callees.AsStackEnumerable().Any(callee, static (known, added) => known.IsEqualTo(added)))
            {
                callees.Add(callee);
            }
        }

        return callees.ToImmutable();
    }
}
