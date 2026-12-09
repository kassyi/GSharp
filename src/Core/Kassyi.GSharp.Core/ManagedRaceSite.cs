using System.ComponentModel;

namespace Kassyi.GSharp.Core;

/// <summary>
/// The place in the user's source of one access that the managed path reports to the race entry
/// (<see cref="ManagedGpuContext.__gsharp_race_read"/> and its siblings), so that the report can name it. For generated
/// code and the Core implementation only.
/// </summary>
/// <param name="File">The source file name.</param>
/// <param name="Line">The 1-based line.</param>
/// <param name="Column">The 1-based column.</param>
/// <param name="Member">The kernel or device function that holds the access, as the user wrote its name.</param>
/// <param name="Kind">What the access does.</param>
/// <param name="Check">Whether the race detector checks the site.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct ManagedRaceSite(
    string File,
    int Line,
    int Column,
    string Member,
    ManagedRaceAccessKind Kind,
    ManagedRaceSiteCheck Check = ManagedRaceSiteCheck.Checked)
{
    /// <summary>
    /// The site of an access that the detector checks. Kept so that a site table compiled against the five-argument
    /// form still binds to it.
    /// </summary>
    /// <param name="file">The source file name.</param>
    /// <param name="line">The 1-based line.</param>
    /// <param name="column">The 1-based column.</param>
    /// <param name="member">The kernel or device function that holds the access.</param>
    /// <param name="kind">What the access does.</param>
    public ManagedRaceSite(string file, int line, int column, string member, ManagedRaceAccessKind kind)
        : this(file, line, column, member, kind, ManagedRaceSiteCheck.Checked)
    {
    }
}
