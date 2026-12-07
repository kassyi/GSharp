using System.ComponentModel;

namespace Kassyi.GSharp.Core;

/// <summary>
/// One report that the managed path made to a race entry while the reports were being collected, for the tests that
/// check that the generated code reports every access.
/// </summary>
/// <param name="Kind">The entry that was called.</param>
/// <param name="Address">The address the call passed.</param>
/// <param name="Size">The size in bytes of the location.</param>
/// <param name="Family">The atomic family; <see cref="ManagedRaceAtomicFamily.Add"/> for a read or a write.</param>
/// <param name="Operand">The operand of an atomic, zero-extended; 0 for a read or a write.</param>
/// <param name="Operand2">The second operand of a compare-and-swap (the value compared with); 0 otherwise.</param>
/// <param name="UsesResult">Whether an atomic's result is used.</param>
/// <param name="Site">The site number the call passed.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct ManagedRaceReport(
    ManagedRaceAccessKind Kind,
    nint Address,
    int Size,
    ManagedRaceAtomicFamily Family,
    ulong Operand,
    ulong Operand2,
    bool UsesResult,
    int Site);
