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
    // [WHY] The strongly connected components of the call graph are found once per compilation, not once per function:
    // a search from each function costs the square of the number of functions on a ring or a chain
    private static readonly ConditionalWeakTable<Compilation, RecursionGraph> s_graphs = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, ImmutableArray<IMethodSymbol>> s_callees = new();

    /// <summary>
    /// Whether <paramref name="method"/> (a device function, a member of a struct that is emitted, a constructor, an
    /// accessor or an operator) can reach itself through the calls of its body, directly or through other methods.
    /// </summary>
    public static bool IsRecursive(IMethodSymbol method, Compilation compilation)
    {
        var start = SuspensionAnalysis.ToCanonicalDefinitionPart(method.GetConstructedReducedFrom() ?? method);
        return GetGraph(compilation).IsRecursive(start);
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
        foreach (var (method, recursive) in GetGraph(compilation).Reach(start))
        {
            if (recursive && !method.IsEqualTo(start))
            {
                found.Add(method);
            }

            AddRecursiveLocalFunctions(method, compilation, found);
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

    private static RecursionGraph GetGraph(Compilation compilation) =>
        s_graphs.GetValue(compilation, static c => new RecursionGraph(c, m => GetCallees(m, c)));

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
        var added = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        foreach (var site in DirectCallees.Of(bodies, TypeArgumentMap.Of(method), compilation))
        {
            var callee = SuspensionAnalysis.ToCanonicalDefinitionPart(site.Callee.GetConstructedReducedFrom() ?? site.Callee);
            var definition = DeviceFunctionEffects.GetDefinition(callee);
            if (callee.MethodKind != MethodKind.LocalFunction &&
                !DeviceFunctionBodies.IsDefaultStructConstructor(definition) &&
                !SuspensionAnalysis.IsAutoPropertyAccessor(definition) &&
                added.Add(callee))
            {
                callees.Add(callee);
            }
        }

        return callees.ToImmutable();
    }
}
