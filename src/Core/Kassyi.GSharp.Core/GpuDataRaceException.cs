namespace Kassyi.GSharp.Core;

/// <summary>
/// The exception that a kernel launched on the managed path throws when two GPU threads of one block access the same
/// memory without anything that orders the two accesses, and at least one of them writes it.
/// </summary>
/// <remarks>
/// <para>
/// On the GPU the result of such a pair of accesses is undefined, so G# reports it instead of choosing a result. The
/// message names the memory (an argument and the element, shared memory or the device heap), the two accesses with
/// their place in the source and the two threads, and the form that orders them. Two accesses are ordered by a block
/// barrier (<c>Gpu.SyncThreads()</c>) or, between lanes of one warp, by a <c>Gpu.SyncWarp</c> whose mask holds both
/// lanes. A shuffle, a vote or a reduction does not order memory. Two atomic operations never race with each other,
/// whatever their kind and whether they use their result; a plain access that nothing orders against an atomic one does.
/// </para>
/// <para>
/// Only the managed path detects races; the native CPU build and CUDA run the kernel as it is. Accesses of different
/// blocks, of memory that the launch did not pass to the detector (for example a pointer argument) and of the sites
/// that the detector cannot check precisely are not reported.
/// </para>
/// </remarks>
/// <param name="message">The description of the race.</param>
public sealed class GpuDataRaceException(string message) : InvalidOperationException(message)
{
    /// <summary>
    /// The thread of the two that has the smaller number in its block: the thread a launch attributes the failure to when
    /// several threads fail.
    /// </summary>
    internal int AttributedThread { get; init; }
}
