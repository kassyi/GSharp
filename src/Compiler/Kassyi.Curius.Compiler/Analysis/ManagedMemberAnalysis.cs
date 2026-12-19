namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the members of user structs that need a managed copy (<see cref="ManagedMemberKinds"/>), and the members that a
/// body reaches through a <c>using</c> (#1073).
/// </summary>
/// <remarks>
/// The managed path runs a struct member as the user's own C# method, which no generated code is part of; a member
/// whose body holds an operator macro would throw <c>GpuOnlyException</c> there. This is the question
/// <see cref="ManagedVersionAnalysis"/> answers for the device functions, asked of the members that are not device
/// functions.
/// </remarks>
internal static class ManagedMemberAnalysis
{
    // Only the queried member is cached, as in ManagedVersionAnalysis: a walk that stops at a visited member would record
    // a wrong answer for the members inside a cycle
    private static readonly PerCompilationSymbolCache<IMethodSymbol, ManagedCopyNeed> s_needs = new();

    // The members being asked about on this thread: a member that calls a device function that uses it again is not
    // asked about twice
    [ThreadStatic]
    private static HashSet<IMethodSymbol>? t_inProgress;

    /// <summary>
    /// How much the managed path needs a copy of <paramref name="member"/>: <see cref="ManagedCopyNeed.Required"/> when
    /// its body holds an operator macro, a float or double StackLinq Sum or Gpu.InlinePtx, or calls a device function or
    /// a member that needs a copy; <see cref="ManagedCopyNeed.Improves"/> when only an integer division does. A member
    /// without a body in the compilation needs none.
    /// </summary>
    public static ManagedCopyNeed NeedOf(IMethodSymbol member, Compilation compilation)
    {
        var definition = member.OriginalDefinition;
        if (ManagedMemberKinds.Classify(definition) == ManagedMemberKind.None)
        {
            return ManagedCopyNeed.None;
        }

        var cache = s_needs.For(compilation);
        if (cache.TryGetValue(definition, out var known))
        {
            return known;
        }

        var inProgress = t_inProgress ??= new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        if (!inProgress.Add(definition))
        {
            return ManagedCopyNeed.None;
        }

        try
        {
            var need = Compute(definition, compilation);

            // [WHY] An answer found while another member is being asked about may lack what that member holds, when the
            // two call each other: only the answer to the question that was asked is kept
            if (inProgress.Count == 1)
            {
                cache.TryAdd(definition, need);
            }

            return need;
        }
        finally
        {
            inProgress.Remove(definition);
        }
    }

    /// <summary>
    /// The members of user structs that <paramref name="bodies"/> run through a <c>using</c> statement or a <c>using</c>
    /// declaration (<see cref="ManagedMemberKinds.Classify"/>), with the node that runs each, as
    /// <see cref="DirectCallees"/> finds the calls of a body.
    /// </summary>
    /// <remarks>
    /// An explicit call of <c>Dispose</c> is not one of them: in device code it needs <c>[GpuDeviceFunction]</c>
    /// (CURI0107), and a call of a device function runs its managed version.
    /// </remarks>
    internal static ImmutableArray<CalleeSite> GetReached(IReadOnlyList<SyntaxNode> bodies, Compilation compilation)
    {
        var reached = ImmutableArray.CreateBuilder<CalleeSite>();
        foreach (var site in DirectCallees.Of(bodies, TypeArgumentMap.None, compilation))
        {
            if (site.Site is UsingStatementSyntax or LocalDeclarationStatementSyntax &&
                ManagedMemberKinds.Classify(site.Callee.OriginalDefinition) != ManagedMemberKind.None)
            {
                reached.Add(new CalleeSite(site.Callee.OriginalDefinition, site.Site));
            }
        }

        return reached.ToImmutable();
    }

    /// <summary>The block or expression body of <paramref name="declaration"/>, which has one.</summary>
    internal static SyntaxNode BodyOf(MethodDeclarationSyntax declaration) =>
        (SyntaxNode?)declaration.Body ?? declaration.ExpressionBody ??
        throw new InvalidOperationException($"The method '{declaration.Identifier.ValueText}' has no body.");

    /// <summary>
    /// The members that <paramref name="node"/> (a <c>using</c> statement or declaration) runs itself, not through the
    /// nodes in it.
    /// </summary>
    internal static ImmutableArray<IMethodSymbol> GetReachedAt(SyntaxNode node, SemanticModel model)
    {
        if (node is not (UsingStatementSyntax or LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 }))
        {
            return ImmutableArray<IMethodSymbol>.Empty;
        }

        var members = ImmutableArray.CreateBuilder<IMethodSymbol>();
        foreach (var site in GetReached([node], model.Compilation))
        {
            if (site.Site == node)
            {
                members.Add(site.Callee);
            }
        }

        return members.ToImmutable();
    }

    /// <summary>The <c>Dispose</c> that a <c>using</c> of <paramref name="resource"/> runs, when it is a struct member that gets a copy.</summary>
    internal static IMethodSymbol? FindDispose(ITypeSymbol? resource, Compilation compilation) =>
        resource is INamedTypeSymbol { TypeKind: TypeKind.Struct } type &&
        type.SpecialType == SpecialType.None &&
        UsingDisposeLookup.Find(type, compilation)?.OriginalDefinition is { } dispose &&
        ManagedMemberKinds.Classify(dispose) == ManagedMemberKind.Dispose
            ? dispose
            : null;

    /// <summary>
    /// What makes <paramref name="member"/> need a copy, as a noun phrase for CURI0134 (<c>an operator macro</c>, <c>a call
    /// of 'F', which needs the managed path's own rewrite</c>).
    /// </summary>
    public static string Describe(IMethodSymbol member, Compilation compilation)
    {
        if (!member.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return "a construct";
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        foreach (var node in declaration.DescendantNodes())
        {
            if (ManagedRewriteClassifier.NeedOf(node, model) == ManagedCopyNeed.Required &&
                ManagedRewriteClassifier.Describe(node, model) is { } description)
            {
                return description;
            }
        }

        foreach (var callee in ManagedVersionAnalysis.GetReferencedDeviceFunctions(declaration, model))
        {
            if (ManagedVersionAnalysis.Needs(callee, compilation))
            {
                return $"a call of '{callee.Name}', which needs the managed path's own rewrite";
            }
        }

        foreach (var reached in GetReached([BodyOf(declaration)], compilation))
        {
            if (NeedOf(reached.Callee, compilation) == ManagedCopyNeed.Required)
            {
                return $"a call of '{reached.Callee.ContainingType.Name}.{reached.Callee.Name}', " +
                       "which needs the managed path's own rewrite";
            }
        }

        return "a construct";
    }

    private static ManagedCopyNeed Compute(IMethodSymbol member, Compilation compilation)
    {
        if (!member.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree) ||
            !declaration.HasBody())
        {
            return ManagedCopyNeed.None;
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        var need = ManagedCopyNeed.None;
        foreach (var node in declaration.DescendantNodes())
        {
            var nodeNeed = ManagedRewriteClassifier.NeedOf(node, model);
            if (nodeNeed == ManagedCopyNeed.Required)
            {
                return ManagedCopyNeed.Required;
            }

            if (nodeNeed > need)
            {
                need = nodeNeed;
            }
        }

        foreach (var callee in ManagedVersionAnalysis.GetReferencedDeviceFunctions(declaration, model))
        {
            if (ManagedVersionAnalysis.Needs(callee, compilation))
            {
                return ManagedCopyNeed.Required;
            }
        }

        foreach (var reached in GetReached([BodyOf(declaration)], compilation))
        {
            var reachedNeed = NeedOf(reached.Callee, compilation);
            if (reachedNeed > need)
            {
                need = reachedNeed;
            }
        }

        return need;
    }
}
