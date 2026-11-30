namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum;

/// <summary>
/// Holds the one capture session that <see cref="CapturedStreamGraph"/> runs on a workspace at a time, and tells each
/// thread whether it is the thread that runs it.
/// </summary>
/// <remarks>
/// Owned by <see cref="DefaultGpuMemoryManager"/>, which closes the slot when it is disposed. The session is seen only
/// from the thread that began it: another thread allocating or freeing meanwhile is not part of the capture and goes
/// through the shared pool (or the driver's capture query).
/// </remarks>
/// <param name="workspaceStream">The workspace stream, where a capture without a stream of its own records.</param>
internal sealed class CaptureSessionSlot(IntPtr workspaceStream)
{
    // The capture CapturedStreamGraph is running on this workspace, if any
    private CaptureDeferral? _active;
    private int _closed;

    /// <summary>
    /// Gets the session of the capture the calling thread runs, or <see langword="null"/> when this thread runs none.
    /// </summary>
    internal CaptureDeferral? Current =>
        Volatile.Read(ref _active) is { } session && session.ThreadId == Environment.CurrentManagedThreadId
            ? session
            : null;

    // The stream that the calling thread's work goes to: the stream of the capture this thread runs, else the
    // workspace stream.
    internal IntPtr CurrentStream => Current?.Stream ?? workspaceStream;

    /// <summary>
    /// Starts deferring the frees of a capture on the workspace stream.
    /// </summary>
    /// <returns>The deferral to pass to <see cref="End"/>.</returns>
    /// <exception cref="InvalidOperationException">Another capture is already running on this workspace.</exception>
    internal CaptureDeferral Begin() => Begin(workspaceStream);

    /// <summary>
    /// Starts deferring the frees of a capture that records on <paramref name="captureStream"/>.
    /// </summary>
    /// <param name="captureStream">The stream that receives the calling thread's work during the capture.</param>
    /// <returns>The deferral to pass to <see cref="End"/>.</returns>
    /// <exception cref="InvalidOperationException">Another capture is already running on this workspace.</exception>
    internal CaptureDeferral Begin(IntPtr captureStream) =>
        TryBegin(captureStream, out var deferral)
            ? deferral
            : throw new InvalidOperationException("A CUDA graph capture is already running on this workspace.");

    /// <summary>
    /// Tries to start deferring the frees of a capture that records on <paramref name="captureStream"/>.
    /// Returns <see langword="false"/> without throwing if another capture is already running on this workspace.
    /// </summary>
    /// <param name="captureStream">The stream that receives the calling thread's work during the capture.</param>
    /// <param name="deferral">
    /// When this method returns <see langword="true"/>, the deferral to pass to <see cref="End"/>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the deferral started; <see langword="false"/> if another capture is already active.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The memory manager (its workspace) has been disposed.</exception>
    internal bool TryBegin(IntPtr captureStream, [NotNullWhen(true)] out CaptureDeferral? deferral)
    {
        if (Volatile.Read(ref _closed) == 1)
        {
            throw new ObjectDisposedException(nameof(DefaultGpuMemoryManager));
        }

        var candidate = new CaptureDeferral(Environment.CurrentManagedThreadId, captureStream);
        if (Interlocked.CompareExchange(ref _active, candidate, null) is not null)
        {
            deferral = null;
            return false;
        }

        deferral = candidate;
        return true;
    }

    /// <summary>
    /// Ends <paramref name="deferral"/> (after the capture ended, also when it failed).
    /// </summary>
    /// <param name="deferral">The deferral returned by <see cref="Begin(IntPtr)"/> or <see cref="TryBegin"/>.</param>
    /// <returns>
    /// The buffers freed during the capture and not taken again, which now belong to the graph, and the handles the
    /// capture read that the graph does not own (operands and target), whose liveness the graph checks before a launch.
    /// </returns>
    internal CapturedResources End(CaptureDeferral deferral)
    {
        Interlocked.CompareExchange(ref _active, null, deferral);
        return deferral.Complete();
    }

    // After this, no capture can begin: the memory manager has been disposed.
    internal void Close() => Volatile.Write(ref _closed, 1);
}
