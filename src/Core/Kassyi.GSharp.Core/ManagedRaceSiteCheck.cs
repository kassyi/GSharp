using System.ComponentModel;

namespace Kassyi.GSharp.Core;

/// <summary>
/// Whether the race detector of the managed path checks an access site (<see cref="ManagedRaceSite.Check"/>). For
/// generated code and the Core implementation only.
/// </summary>
/// <remarks>
/// A site that reports less than what the code does cannot be checked without rejecting correct code (a property of a
/// struct reports its whole receiver), and a site that the GPU orders by itself would be taken for a plain access. Such
/// a site is not checked: the detector may miss a race there, but never reports one that is not.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public enum ManagedRaceSiteCheck
{
    /// <summary>The site is checked.</summary>
    Checked,

    /// <summary>
    /// The site reads or writes the receiver of a property of a struct as a whole, because an accessor is not a device
    /// function and reports no access of its own.
    /// </summary>
    AccessorReceiver,

    /// <summary>
    /// The site is <c>Volatile.Read</c>, <c>Volatile.Write</c> or an access to a <c>volatile</c> field, which the GPU
    /// does not treat as a plain access.
    /// </summary>
    Volatile,

    /// <summary>
    /// The site writes a location whose value may make the thread wait for the others (a compound assignment, an
    /// increment, a deconstruction or an assignment through an <c>out</c> parameter whose value calls a barrier or a warp
    /// collective, or reaches one through an operator, a constructor or a getter of the user's code). The write is
    /// reported before the wait, in an epoch that the wait may end, so a check could report a race that the barrier orders.
    /// </summary>
    WaitingValue
}
