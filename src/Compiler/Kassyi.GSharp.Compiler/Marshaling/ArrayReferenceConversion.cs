namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// How the launcher turns an argument into the value that a kernel assigned to its <c>ref</c> / <c>out</c> array
/// parameter, once the value read back lies within the argument at an element offset
/// (<see cref="ArrayReferenceWriteBack"/>).
/// </summary>
internal enum ArrayReferenceConversion
{
    /// <summary>The argument itself, when the value covers all of it: <c>&lt;argument&gt;</c> (a <c>T[]</c> or an <c>ImmutableArray&lt;T&gt;</c>).</summary>
    Whole,

    /// <summary><c>&lt;argument&gt;.Slice(offset, length)</c>: a span, a memory or a segment of the same kind.</summary>
    Slice,

    /// <summary><c>MemoryExtensions.AsSpan(&lt;argument&gt;, offset, length)</c>: an array or a segment as a span.</summary>
    AsSpan,

    /// <summary><c>&lt;argument&gt;.Span.Slice(offset, length)</c>: a memory as a span.</summary>
    MemorySpan,

    /// <summary><c>&lt;argument&gt;.AsSpan().Slice(offset, length)</c>: an <c>ImmutableArray&lt;T&gt;</c> as a read-only span.</summary>
    ImmutableSpan,

    /// <summary><c>MemoryExtensions.AsMemory(&lt;argument&gt;, offset, length)</c>: an array or a segment as a memory.</summary>
    AsMemory,

    /// <summary><c>&lt;argument&gt;.AsMemory().Slice(offset, length)</c>: an <c>ImmutableArray&lt;T&gt;</c> as a read-only memory.</summary>
    ImmutableMemory,

    /// <summary><c>new ArraySegment&lt;T&gt;(&lt;argument&gt;, offset, length)</c>: an array as a segment.</summary>
    NewSegment
}
