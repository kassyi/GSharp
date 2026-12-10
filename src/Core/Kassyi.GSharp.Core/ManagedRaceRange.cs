using System.ComponentModel;

namespace Kassyi.GSharp.Core;

/// <summary>
/// A range of memory that the launch of a kernel on the managed path passes to the race detector: the data of an array,
/// a span or a reference argument, which the launch has pinned for its whole run. For generated code only.
/// </summary>
/// <param name="Start">The address of the first byte, which stays valid until the launch ends.</param>
/// <param name="Length">The size of the range in bytes.</param>
/// <param name="ElementSize">The size in bytes of one element, which is the unit that a race is told apart in.</param>
/// <param name="Name">The name of the argument as the user wrote it, which a report names the range by.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct ManagedRaceRange(nint Start, nint Length, int ElementSize, string Name);
