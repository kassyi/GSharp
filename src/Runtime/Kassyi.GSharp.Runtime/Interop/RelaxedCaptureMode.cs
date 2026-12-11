namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// Sets the calling thread to relaxed stream capture mode until it is disposed, then restores the mode it had. Use it in
/// a <c>using</c> statement around driver calls that touch only streams that are not being captured.
/// </summary>
/// <remarks>
/// <para>
/// A thread that captures a stream in global or thread-local mode (or any thread, while another thread captures in global
/// mode) is refused the calls that the driver counts as potentially unsafe, such as a stream synchronization, and the
/// refused call invalidates the capture. In relaxed mode the thread is not refused them. A call that conflicts with the
/// capture by its nature (synchronizing the stream that is being captured) stays refused.
/// </para>
/// <para>
/// The mode belongs to the calling thread, so dispose it on the thread that created it (do not <c>await</c> inside the
/// scope).
/// </para>
/// </remarks>
internal readonly ref struct RelaxedCaptureMode
{
    private readonly CUstreamCaptureMode _previous;

    private RelaxedCaptureMode(CUstreamCaptureMode previous) => _previous = previous;

    /// <summary>Sets the relaxed mode on the calling thread.</summary>
    /// <returns>The scope that restores the previous mode on <see cref="Dispose"/>.</returns>
    /// <exception cref="CudaException">The driver refused to set the mode; the mode is unchanged.</exception>
    public static RelaxedCaptureMode Enter()
    {
        var mode = CUstreamCaptureMode.Relaxed;
        CudaException.ThrowIfError(CudaDriverApi.cuThreadExchangeStreamCaptureMode(ref mode));
        return new RelaxedCaptureMode(mode);
    }

    /// <summary>Restores the mode that the thread had when <see cref="Enter"/> was called.</summary>
    public void Dispose()
    {
        // [WHY] The scope ends in a finally, where a failure of the restore must not replace the exception of the
        // calls inside it; the driver refuses the exchange only when the context is already lost
        var mode = _previous;
        var result = CudaDriverApi.cuThreadExchangeStreamCaptureMode(ref mode);
        if (result != CUresult.CudaSuccess)
        {
            Logger.Warning(nameof(RelaxedCaptureMode),
                $"The stream capture mode of the thread could not be restored to {_previous}: {result}.");
        }
    }
}
