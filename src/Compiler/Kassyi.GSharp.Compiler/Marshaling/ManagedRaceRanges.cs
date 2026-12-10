namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// The memory ranges that a managed launch hands to the race detector (<see cref="ManagedRaceRangeEmitter"/>): the
/// <c>fixed</c> statements that pin the data of the arguments for the launch, and the expressions that make the range
/// of each.
/// </summary>
/// <param name="Pins">The <c>fixed (...)</c> statements, in the order they are written (without a body).</param>
/// <param name="Ranges">The <c>new(...)</c> expressions of the ranges, which the pins and the argument locals feed.</param>
internal readonly record struct ManagedRaceRanges(ImmutableArray<string> Pins, ImmutableArray<string> Ranges)
{
    /// <summary>Whether the launch has no range to hand over (its arguments hold no data the detector sees).</summary>
    public bool IsEmpty => Ranges.IsDefaultOrEmpty;
}
