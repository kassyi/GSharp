using System.ComponentModel;

namespace Kassyi.GSharp.Core;

/// <summary>What an access site of the managed path does to the memory it names (<see cref="ManagedRaceSite"/>).</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public enum ManagedRaceAccessKind
{
    /// <summary>The site reads the location.</summary>
    Read,

    /// <summary>The site writes the location.</summary>
    Write,

    /// <summary>The site reads and writes the location (a compound assignment, <c>++</c>, <c>--</c>).</summary>
    ReadWrite,

    /// <summary>The site is an atomic operation (<c>Interlocked.*</c>, <c>Gpu.Atomic*</c>).</summary>
    Atomic
}
