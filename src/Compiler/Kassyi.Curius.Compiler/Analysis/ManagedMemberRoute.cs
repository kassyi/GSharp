namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>How a call of a struct member is written on the managed path.</summary>
internal enum ManagedRouteForm
{
    /// <summary>The user's member runs as written.</summary>
    None,

    /// <summary>The member needs a copy that cannot be written (CURI0134): a kernel that reaches it cannot run.</summary>
    Unavailable,

    /// <summary>A static method of the holder that takes the struct by reference: <c>H.__curius_managed_Dispose(ref s)</c>.</summary>
    StaticDispose
}

/// <summary>
/// The decision for one call of a member of a user struct on the managed path (#1073): whether it runs the user's member
/// or the copy in the holder class of the struct (<see cref="ManagedHolderPlan"/>), and where the copy is.
/// </summary>
/// <param name="Kind">The kind of the member.</param>
/// <param name="Form">How the call is written.</param>
/// <param name="HolderName">The <c>global::</c> name of the holder class, for <see cref="ManagedRouteForm.StaticDispose"/>.</param>
/// <param name="GeneratedName">The name of the copy in the holder.</param>
/// <param name="UnavailableReason">Why the copy cannot be written, for <see cref="ManagedRouteForm.Unavailable"/>.</param>
/// <param name="IsReadOnly">The member is <c>readonly</c> (or its struct is): the copy takes the struct by <c>in</c>, so that a call of a member that changes the struct runs on a copy as in C#.</param>
internal readonly record struct ManagedMemberRoute(
    ManagedMemberKind Kind,
    ManagedRouteForm Form,
    string HolderName,
    string GeneratedName,
    string? UnavailableReason,
    bool IsReadOnly = false)
{
    /// <summary>The route of a member that runs as the user wrote it.</summary>
    public static ManagedMemberRoute None => new(ManagedMemberKind.None, ManagedRouteForm.None, "", "", null);
}

/// <summary>
/// Decides the route of a struct member (<see cref="ManagedMemberRoute"/>). The rewriter of the managed bodies, the
/// generation of the holder and the analyses of what a kernel reaches all ask here, so that they cannot disagree.
/// </summary>
internal static class ManagedMemberRoutes
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, ManagedMemberRoute> s_routes = new();

    /// <summary>
    /// The route of <paramref name="member"/>: <see cref="ManagedRouteForm.StaticDispose"/> when the managed path needs a
    /// copy of it and the copy can be written, <see cref="ManagedRouteForm.Unavailable"/> when it needs one that cannot
    /// be written (<see cref="ManagedCopyNeed.Required"/> only), otherwise <see cref="ManagedMemberRoute.None"/>. A
    /// member of another assembly is not routed.
    /// </summary>
    public static ManagedMemberRoute Of(IMethodSymbol member, Compilation compilation)
    {
        var definition = member.OriginalDefinition;
        var kind = ManagedMemberKinds.Classify(definition);
        if (kind == ManagedMemberKind.None)
        {
            return ManagedMemberRoute.None;
        }

        var cache = s_routes.For(compilation);
        return cache.GetOrAdd(definition, m => Decide(m, kind, compilation));
    }

    // __curius_managed_Dispose, and __curius_managed_explicit_Dispose for the explicit implementation of IDisposable. The
    // copy is named after the member, not after its path, because it lives in the holder of its struct (GlobalCppNames
    // has no path for the name of an explicit implementation, which holds dots)
    private static string GetGeneratedName(IMethodSymbol member) =>
        CuriusInternalNames.ManagedVersion.MethodPrefix +
        (member.MethodKind == MethodKind.ExplicitInterfaceImplementation ? "explicit_" : "") +
        nameof(IDisposable.Dispose);

    private static ManagedMemberRoute Decide(IMethodSymbol member, ManagedMemberKind kind, Compilation compilation)
    {
        if (!member.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree) ||
            !declaration.HasBody())
        {
            return ManagedMemberRoute.None;
        }

        var need = ManagedMemberAnalysis.NeedOf(member, compilation);
        if (need == ManagedCopyNeed.None)
        {
            return ManagedMemberRoute.None;
        }

        var plan = ManagedHolderPlan.Of(member.ContainingType);
        var reason = plan.Place == ManagedHolderPlace.Unavailable
            ? plan.Reason
            : ManagedMemberObstacles.FindInBody(member, plan, compilation);
        if (reason is not null)
        {
            // A copy that only improves a corner is not worth a warning: the user's member still runs
            return need == ManagedCopyNeed.Required
                ? new ManagedMemberRoute(kind, ManagedRouteForm.Unavailable, "", "", reason)
                : ManagedMemberRoute.None;
        }

        return new ManagedMemberRoute(kind, ManagedRouteForm.StaticDispose, plan.FullName,
            GetGeneratedName(member), null, member.IsReadOnly || member.ContainingType.IsReadOnly);
    }
}
