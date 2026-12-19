namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>Where a struct declaration with a member to copy is, for the incremental pipeline (the nodes do not compare).</summary>
internal readonly record struct ManagedMemberSite(SyntaxTree Tree, TextSpan Span);

/// <summary>The generated file that holds the managed copies of the members of one struct.</summary>
/// <param name="HintName">The hint name of the file.</param>
/// <param name="Text">The source of the file.</param>
internal readonly record struct ManagedMemberSource(string HintName, string Text);

/// <summary>
/// Writes the holder class of each user struct that has a member to copy for the managed path (#1073): a static class that
/// Curius writes beside the struct, which holds the copies the managed bodies call instead of the members. The struct is
/// not changed.
/// </summary>
internal static class ManagedMemberHolders
{
    /// <summary>The suffix of the hint name of the file of a holder (after the path of the struct).</summary>
    public const string HintSuffix = ".ManagedMembers.g.cs";

    /// <summary>Whether <paramref name="node"/> declares a struct with a method named <c>Dispose</c>, which may be copied.</summary>
    public static bool IsCandidate(SyntaxNode node) =>
        node is StructDeclarationSyntax or RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: (int)SyntaxKind.StructKeyword } &&
        ((TypeDeclarationSyntax)node).Members
            .AsStackEnumerable()
            .Any(static member => member is MethodDeclarationSyntax { Identifier.ValueText: nameof(IDisposable.Dispose) });

    /// <summary>
    /// The holders of the structs at <paramref name="sites"/> that have a member to copy, one file for each struct.
    /// </summary>
    public static EquatableArray<ManagedMemberSource> Render(ImmutableArray<ManagedMemberSite> sites,
        Compilation compilation, bool referencesStackLinq)
    {
        var sources = ImmutableArray.CreateBuilder<ManagedMemberSource>();
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var site in sites)
        {
            if (!compilation.ContainsSyntaxTree(site.Tree) ||
                site.Tree.GetRoot().FindNode(site.Span) is not TypeDeclarationSyntax declaration ||
                compilation.GetCachedSemanticModel(site.Tree).GetDeclaredSymbol(declaration) is not { } type ||
                !seen.Add(type.OriginalDefinition))
            {
                continue;
            }

            if (Write(type.OriginalDefinition, compilation, referencesStackLinq) is { } source)
            {
                sources.Add(source);
            }
        }

        return sources.ToImmutable().AsEquatableArray();
    }

    private static ManagedMemberSource? Write(INamedTypeSymbol type, Compilation compilation, bool referencesStackLinq)
    {
        var members = ImmutableArray.CreateBuilder<(IMethodSymbol Member, ManagedMemberRoute Route)>();
        foreach (var candidate in type.GetMembers())
        {
            if (candidate is IMethodSymbol member &&
                ManagedMemberKinds.Classify(member) != ManagedMemberKind.None &&
                ManagedMemberRoutes.Of(member, compilation) is { Form: ManagedRouteForm.StaticDispose } route)
            {
                members.Add((member, route));
            }
        }

        if (members.Count == 0)
        {
            return null;
        }

        var plan = ManagedHolderPlan.Of(type);
        var accessors = new ManagedAccessorSet(plan, compilation);
        using var holder = new SourceWriter();

        // <accessibility> static class <name> { <copies> <stubs> }
        holder.AppendLine(ManagedStateMachineEmitter.EditorBrowsableNever);
        holder.AppendLine($"{plan.Keywords} static class {plan.Name}");
        using (holder.Scope())
        {
            foreach (var (member, route) in members)
            {
                var declaration = member.DeclaringSyntaxReferences[0].GetSyntax();
                var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
                holder.AppendLine(ManagedCSharpTranspiler.GenerateMemberCopy(member, route, plan, accessors, model));
            }

            accessors.WriteTo(holder);
        }

        var symbols = RemovedCalls.GetSymbolsToDefine(type, compilation);
        var text = plan.Container is { } container
            ? WrapperEmitter.GenerateDeviceStateMachines(HostClassHeader.Create(container, compilation),
                [holder.ToString()], referencesStackLinq)
            : WrapperEmitter.GenerateManagedMemberHolder(ManagedHolderPlan.Namespace, symbols, holder.ToString(),
                referencesStackLinq);
        return new ManagedMemberSource(GlobalCppNames.GetHintName(type, HintSuffix), text);
    }
}
