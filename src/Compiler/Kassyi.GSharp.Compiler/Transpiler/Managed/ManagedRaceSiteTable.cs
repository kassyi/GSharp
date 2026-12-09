using Microsoft.CodeAnalysis.CSharp;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// The names of the table of access sites of one generated managed body, and its text: the places in the user's source
/// of the accesses that the body reports to the race entries, which the race report names by the number of its site.
/// </summary>
/// <param name="Sites">The name of the static field that holds the table.</param>
/// <param name="FirstSite">The name of the static field that holds the site number of the first entry of the table.</param>
internal readonly record struct ManagedRaceSiteNames(string Sites, string FirstSite)
{
    /// <summary>The tag of the names of the state machine of a kernel or of a device function that suspends.</summary>
    public const string StateMachineTag = "sm_";

    /// <summary>The tag of the names of the managed version of a device function that does not suspend.</summary>
    public const string ManagedVersionTag = "managed_";

    /// <summary>The tag of the names of the stack form of a kernel or a device function.</summary>
    public const string StackFormTag = "stack_";

    /// <summary>
    /// The names of the table of <paramref name="method"/>'s body of the form with <paramref name="tag"/>: the forms of
    /// one method (its state machine, its stack form) each have a table of their own.
    /// </summary>
    public static ManagedRaceSiteNames Create(string tag, IMethodSymbol method) =>
        new(GlobalCppNames.GetKernelDerivedName(GSharpInternalNames.RaceAccess.SitesPrefix + tag, method),
            GlobalCppNames.GetKernelDerivedName(GSharpInternalNames.RaceAccess.FirstSitePrefix + tag, method));
}

/// <summary>Writes the table of access sites of a managed body (<see cref="ManagedRaceSiteNames"/>).</summary>
internal static class ManagedRaceSiteTable
{
    private const string SiteType = "global::Kassyi.GSharp.Core.ManagedRaceSite";
    private const string KindType = "global::Kassyi.GSharp.Core.ManagedRaceAccessKind";
    private const string CheckType = "global::Kassyi.GSharp.Core.ManagedRaceSiteCheck";

    /// <summary>
    /// Writes the table and the registration that gives its first site number, as two static fields of the class that
    /// holds the body; nothing for a body that reports no access. The sites are named after <paramref name="member"/>,
    /// the kernel or device function as the user wrote its name.
    /// </summary>
    public static void Write(SourceWriter writer, in ManagedRaceSiteNames names,
        ImmutableArray<RaceSiteEntry> sites, string member)
    {
        if (sites.IsDefaultOrEmpty)
        {
            return;
        }

        var memberLiteral = SymbolDisplay.FormatLiteral(member, quote: true);
        writer.AppendLine($"private static readonly {SiteType}[] {names.Sites} = new {SiteType}[]");
        writer.AppendLine("{");
        foreach (var site in sites)
        {
            var fileLiteral = SymbolDisplay.FormatLiteral(site.File, quote: true);
            writer.AppendLine(
                $"new {SiteType}({fileLiteral}, {site.Line}, {site.Column}, {memberLiteral}, {GetKind(site.Kind)}" +
                $"{GetCheck(site.Check)}),");
        }

        writer.AppendLine("};");
        writer.AppendLine(
            $"private static readonly int {names.FirstSite} = " +
            $"{ManagedNames.Context}.{GSharpInternalNames.RaceAccess.RegisterSites}({names.Sites});");
    }

    // , global::Kassyi.GSharp.Core.ManagedRaceSiteCheck.<check>, written only for a site that is not checked: a checked
    // site is the default of the argument
    private static string GetCheck(RaceSiteCheck check) => check switch
    {
        RaceSiteCheck.AccessorReceiver => ", " + CheckType + ".AccessorReceiver",
        RaceSiteCheck.Volatile => ", " + CheckType + ".Volatile",
        RaceSiteCheck.WaitingValue => ", " + CheckType + ".WaitingValue",
        _ => string.Empty
    };

    // global::Kassyi.GSharp.Core.ManagedRaceAccessKind.<kind>
    private static string GetKind(RaceSiteKind kind) => kind switch
    {
        RaceSiteKind.Read => KindType + ".Read",
        RaceSiteKind.Write => KindType + ".Write",
        RaceSiteKind.ReadWrite => KindType + ".ReadWrite",
        _ => KindType + ".Atomic"
    };
}
