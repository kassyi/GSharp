using System.Collections.Immutable;

namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// The write-back of one <c>ref</c> / <c>out</c> array parameter that the kernel may assign
/// (<see cref="KernelParameterKind.ArrayReference"/>), planned by <see cref="ArrayReferenceWriteBack.Plan"/>.
/// </summary>
/// <param name="Ordinal">The parameter ordinal.</param>
/// <param name="NullValue">
/// The C# value of a read-back array without data: <c>null</c> for a <c>T[]</c>, the default value of the container
/// (<c>default(global::System.Span&lt;int&gt;)</c>) for a span-like one.
/// </param>
/// <param name="Candidates">
/// The arguments whose elements the read-back array may lie within, the parameter's own value first: every array-like
/// argument of the same element type whose container converts to the parameter's, as an assignment in the kernel can.
/// </param>
internal readonly record struct ArrayReferenceTarget(
    int Ordinal,
    string NullValue,
    ImmutableArray<ArrayReferenceCandidate> Candidates
);
