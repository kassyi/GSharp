namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>What a call of a device function gives its caller (<see cref="UniformityValueReader"/>).</summary>
/// <param name="Return">
/// The variance of the value it returns, a value returned under a divergent branch included.
/// </param>
/// <param name="ByReference">The variance of what it leaves in its <c>ref</c> and <c>out</c> parameters.</param>
/// <param name="Barrier">Whether only some threads reach a barrier in it (§3.2.4, the composed summary).</param>
/// <param name="MemoryAtExit">
/// For each parameter by ordinal, how far the memory it reaches may differ where the function returns, after its own
/// barriers (C9); default when the function was not analyzed (a recursive call).
/// </param>
/// <param name="FieldMemoryAtExit">
/// The same for the memory of each field that it names or passes on to its own calls, keyed by the field a caller's
/// struct argument reaches it by (the declared field, or the property of a backing field), with only the ones that are
/// not <see cref="ThreadVariance.Uniform"/>: a field of a struct argument that it never writes keeps its variance at
/// the call.
/// </param>
/// <param name="OtherFieldMemoryAtExit">
/// The same for every other field: what a write the analysis does not follow left (a <c>ref</c> local bound to a
/// location it does not follow, a write through a pointer, also in a callee), the memory of a property without a
/// backing field or whose getter returns another field (a caller reaches that array by the field behind it), and, when
/// a field may refer to the memory of another (<paramref name="RepointsFields"/>), the memory of every field;
/// <see cref="ThreadVariance.Uniform"/> when there is none of these.
/// </param>
/// <param name="UnfollowedMemoryAtExit">
/// What a write the analysis does not follow left where it returns, in it or in a callee: such a write may reach any
/// memory of the caller; <see cref="ThreadVariance.Uniform"/> when there is none.
/// </param>
/// <param name="RepointsFields">
/// Whether it may make a field refer to the memory of another field in a way the summary does not merge: unless every
/// array, span, <c>SharedMemory&lt;T&gt;</c>, pointer, type parameter or struct holding one that it uses stays on the
/// whitelist of <see cref="FieldAttachment"/> (elements, fields, locals, aliases it merges, calls of functions whose
/// summaries keep this clear). When set, <paramref name="OtherFieldMemoryAtExit"/> holds the memory of every field.
/// </param>
/// <param name="StoresStructs">
/// Whether a struct that holds memory may move from it, or from a callee, into a variable its caller reaches (it
/// returns one, or stores one beyond a local): a caller that made a field of such a struct refer to other memory then
/// sets <paramref name="RepointsFields"/> (<see cref="FieldAttachment"/>).
/// </param>
/// <param name="FieldAliases">
/// The fields of a struct that it reaches through a <c>ref</c> or <c>out</c> parameter (also in a callee) and makes
/// refer to the memory of another field: a caller merges the two (<see cref="FieldAttachment"/>).
/// </param>
/// <param name="BarrierOnEveryPath">
/// The barrier that every path to its return passes: <see cref="ThreadVariance.Uniform"/> a grid barrier,
/// <see cref="ThreadVariance.Grid"/> a block barrier, <see cref="ThreadVariance.Block"/> none.
/// </param>
/// <param name="This">
/// For a constructor or an instance member of a struct, the variance of what it leaves in <c>this</c> (its body reads
/// <c>this</c> as uniform; the caller adds its receiver).
/// </param>
internal readonly record struct CalleeVariance(
    ThreadVariance Return,
    ThreadVariance ByReference,
    BarrierDivergence Barrier,
    ImmutableArray<ThreadVariance> MemoryAtExit,
    ImmutableArray<FieldVariance> FieldMemoryAtExit,
    ThreadVariance OtherFieldMemoryAtExit,
    ThreadVariance UnfollowedMemoryAtExit,
    bool RepointsFields,
    bool StoresStructs,
    ImmutableArray<FieldAlias> FieldAliases,
    ThreadVariance BarrierOnEveryPath,
    ThreadVariance This = ThreadVariance.Uniform);
