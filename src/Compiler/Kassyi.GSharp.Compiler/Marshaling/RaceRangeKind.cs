namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// How the managed launch hands the data of a kernel argument to the race detector as a memory range
/// (<see cref="KernelParameterShape.RaceRange"/>).
/// </summary>
internal enum RaceRangeKind
{
    /// <summary>The argument has no range: the detector does not see its data.</summary>
    None,

    /// <summary>A <c>T[]</c> of an unmanaged <c>T</c>, pinned for the launch.</summary>
    Array,

    /// <summary>A <c>Span&lt;T&gt;</c> or <c>ReadOnlySpan&lt;T&gt;</c> of an unmanaged <c>T</c>.</summary>
    Span,

    /// <summary>A <c>ref</c>, <c>out</c> or <c>in</c> argument of an unmanaged type: one element.</summary>
    Reference
}
