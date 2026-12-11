using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Constants;

namespace Kassyi.GSharp.Stdlib.GpuMath;

/// <summary>
/// Represents a GPU execution context managing memory allocation pools, device workspaces, and backend providers for large integer computations.
/// </summary>
/// <remarks>
/// <para>Instantiating <see cref="GpuWorkspace"/> allocates workspace memory on the active CUDA device. Ensure instances are properly disposed to prevent device memory exhaustion.</para>
/// <para><b>Thread Safety:</b> Instance members are thread-safe for allocation pooling.</para>
/// </remarks>
public class GpuWorkspace : IGpuResourceScope
{
    /// <summary>
    /// Gets the maximum number of 32-bit limbs (words) supported in this context's fixed allocations.
    /// </summary>
    public int MaxWords
    {
        get;
    }

    /// <summary>
    /// Gets the raw native device pointer to the allocated workspace scratchpad memory.
    /// </summary>
    [Obsolete("Legacy native workspace pointers are deprecated and always IntPtr.Zero.")]
    public IntPtr WorkspacePointer => IntPtr.Zero;

    /// <summary>
    /// Gets the active GPU execution engine type.
    /// </summary>
    public GpuExecutionEngine Engine
    {
        get;
    }

    /// <summary>
    /// Gets the active GPU arithmetic execution provider implementation.
    /// </summary>
    public IGpuExecutionProvider Provider => GSharpKernelProvider.Instance;

    /// <summary>
    /// Gets the dedicated CUDA Stream for this context, used for operations, CUDA Graph playback and captures
    /// started on it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// While GpuMath captures an internal graph (<c>GpuBigIntExpr.CompileToGraph</c> or wide <c>ModPow</c>), this
    /// property returns the capture's dedicated non-blocking stream to the capturing thread and always returns this
    /// workspace's own stream to other threads. The resulting graph replays on this workspace's stream.
    /// </para>
    /// <para>
    /// Buffers freed during an internal capture belong to the graph and return to the pool when it is disposed; other
    /// threads using the workspace meanwhile go through the shared pool. A capture started directly on this stream
    /// cannot be tracked: buffers freed during it stay parked until disposal, and allocations come only from the pool.
    /// </para>
    /// </remarks>
    public IntPtr Stream => _manager?.Sessions.CurrentStream ?? _stream;

    // The workspace's own CUDA stream, ignoring any active capture session on the current thread.
    internal IntPtr BaseStream => _stream;

    /// <summary>
    /// Gets the number of streaming multiprocessors (SMs) on the active CUDA device.
    /// This value is used to clamp grid dimensions for cooperative kernel launches.
    /// </summary>
    public int DeviceSmCount
    {
        get; internal set; /*set this value only for tests*/
    }

    /// <summary>
    /// Gets the CUDA device ordinal (<c>CUdevice</c>) of this workspace, or <c>0</c> in CPU fallback mode.
    /// </summary>
    internal int DeviceOrdinal { get; }

    private readonly IntPtr _stream;
    private readonly DefaultGpuMemoryManager? _manager;
    private int _disposed;
    private int _inverseSqrtDoublingRuns;
    private int _inverseSqrtLadderRuns;
    private readonly List<IDisposable> _trackedResources = [];

    /// <summary>
    /// Gets the isolated context of this workspace (zero without one) and the number <c>CudaModuleCache</c> gives it,
    /// so that the caches keyed by that number drop its entries when the workspace destroys the context.
    /// </summary>
    internal (IntPtr Handle, long Id) IsolatedContext { get; }

    /// <summary>
    /// Gets the memory manager for this context.
    /// </summary>
    public IGpuMemoryManager MemoryManager =>
        _manager ?? throw new InvalidOperationException("The workspace has not been initialized.");

    /// <summary>
    /// Gets the device words through which unconverged on-device corrections are reported, or <see langword="null"/> in
    /// CPU fallback mode.
    /// </summary>
    internal GpuCorrectionStatus? CorrectionStatus
    {
        get;
    }

    /// <summary>
    /// Gets the status words of <see cref="CorrectionStatus"/> as a kernel array argument, or a null array without one.
    /// </summary>
    /// <remarks>
    /// Only a CPU fallback workspace has no status words, and it launches no kernel: its operations compute on the host.
    /// The kernels therefore take the status as a non-nullable array; a null one throws where a kernel reads it.
    /// </remarks>
    internal GSharpArrayProxy CorrectionStatusProxy =>
        CorrectionStatus is { } status ? new GSharpArrayProxy(status.DevicePointer, GpuCorrectionStatus.DeviceWords) : default;

    /// <summary>
    /// Gets or sets the bit length threshold for algorithm selection in poly-algorithms like ModPow.
    /// Values smaller than the threshold will use intermediate-scale algorithms (e.g., Host-Loop),
    /// while values greater than or equal to the threshold will dispatch to giant-scale MegaKernels (e.g., NTT).
    /// Default is 1024 bits.
    /// </summary>
    public int PolyAlgorithmThreshold { get; set; } = 1024;

    /// <summary>
    /// Gets or sets the size of a square root, in 32-bit words, above which it takes a half-precision inverse square
    /// root by host-driven precision doubling and one Karp-Markstein step instead of one cooperative mega-kernel.
    /// Default is 11914 words.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The size is the word count of the root: <c>r</c> words for an operand of <c>2r</c> words of
    /// <c>GpuBigIntDivRem.Sqrt</c>, and the significand words of a big-float square root. A root of at most this many
    /// words runs every Newton iteration at full width in one cooperative kernel; a wider root runs a chain of ordinary
    /// launches doubling from two words to half the root, then two products and two squarings at most as wide as it.
    /// </para>
    /// <para>
    /// The result is exactly the same either way; only the time differs. The size at which the two take the same time
    /// depends on the GPU (its number of SMs and its launch latency), so measure it on yours and set it here. The
    /// default, 11914 root words, is where the cooperative mega-kernel stops being the faster path: up to 11914 words
    /// its transforms fit 65536 points, and from 11915 words they need 131072 points, where host-driven precision
    /// doubling is faster. The value comes from the <c>arithmetic sqrt-path</c> benchmark on an idle machine. 0
    /// sends every root to the precision doubling, <see cref="int.MaxValue"/> every root to the mega-kernel.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int SqrtPrecisionDoublingThresholdWords
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    } = 11914;

    /// <summary>
    /// Gets the tuning parameters of the big-float transcendental functions (<c>Exp</c>, <c>Log</c>, <c>Pow</c>) run on
    /// this workspace, on the GPU and in CPU fallback mode alike.
    /// </summary>
    public GpuBigFloatTranscendentalOptions Transcendental
    {
        get;
    } = new();

    /// <summary>
    /// Gets when the big-float <c>Divide</c> and <c>Rsqrt</c> on the GPU cut a divisor or radicand much wider than the
    /// result to its top words; the tests and the benchmarks change it to force the cut on or off.
    /// </summary>
    internal WideOperandOptions WideOperands
    {
        get;
    } = new();

    /// <summary>
    /// Gets the counts of the truncated wide-operand paths of the big-float <c>Divide</c> and <c>Rsqrt</c> on this
    /// workspace, which the tests read to see which path ran.
    /// </summary>
    internal WideOperandCounters WideOperandCounters
    {
        get;
    } = new();

    /// <summary>
    /// Gets the number of inverse square roots this workspace computed by precision doubling, which the tests read to
    /// see which path ran.
    /// </summary>
    internal int InverseSqrtDoublingRuns => Volatile.Read(ref _inverseSqrtDoublingRuns);

    /// <summary>Counts an inverse square root computed by precision doubling.</summary>
    internal void CountInverseSqrtDoubling() => Interlocked.Increment(ref _inverseSqrtDoublingRuns);

    /// <summary>
    /// Gets the number of approximate inverse square roots this workspace computed by the precision-doubling ladder
    /// kernel, which the tests read to see which path ran.
    /// </summary>
    internal int InverseSqrtLadderRuns => Volatile.Read(ref _inverseSqrtLadderRuns);

    /// <summary>Counts an approximate inverse square root computed by the precision-doubling ladder kernel.</summary>
    internal void CountInverseSqrtLadder() => Interlocked.Increment(ref _inverseSqrtLadderRuns);

    /// <summary>
    /// Gets the device copies of the constants that the big-float transcendental functions share (ln 2), uploaded on
    /// first use and released with the workspace.
    /// </summary>
    internal GpuBigFloatConstantCache Constants
    {
        get;
    }

    /// <summary>
    /// Registers a disposable resource to be tracked and deterministically disposed upon workspace disposal.
    /// </summary>
    /// <param name="resource">The disposable resource to track.</param>
    public void Track(IDisposable resource)
    {
        lock (_trackedResources)
        {
            _trackedResources.Add(resource);
        }
    }

    /// <summary>
    /// Creates a nested GPU resource scope. Not currently supported on the root workspace.
    /// </summary>
    /// <returns>A new <see cref="IGpuResourceScope"/> instance.</returns>
    /// <exception cref="NotImplementedException">Thrown unconditionally as nested scopes are not yet supported on the root workspace.</exception>
    [ExcludeFromCodeCoverage] public IGpuResourceScope CreateScope() =>
        throw new NotImplementedException("Nested scopes are not yet supported on GpuWorkspace.");

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuWorkspace"/> class with the specified limb capacity and engine backend.
    /// </summary>
    /// <param name="maxWords">The maximum word count for BigInteger operations.</param>
    /// <param name="engine">The GPU execution backend engine to utilize.</param>
    /// <param name="useIsolatedContext">
    /// Whether to create and use an isolated CUDA context instead of the shared global context. Do not make a
    /// potentially unsafe call (an allocation of a number larger than every pooled buffer, a free, or an event query)
    /// while the stream of an isolated workspace captures in global or thread-local mode: in a context of
    /// <c>cuCtxCreate</c> the driver currently ends the process with an access violation instead of returning
    /// <c>CUDA_ERROR_STREAM_CAPTURE_UNSUPPORTED</c> (NVIDIA bug 7081224). Relaxed mode is not affected.
    /// </param>
    /// <exception cref="InvalidOperationException">Thrown when CUDA context or native workspace allocation fails.</exception>
    public GpuWorkspace(int maxWords, GpuExecutionEngine engine = GpuExecutionEngine.GSharpAot,
        bool useIsolatedContext = false)
    {
        MaxWords = maxWords;
        Engine = engine;

        Constants = new GpuBigFloatConstantCache(this);

        GpuKernelLoader.CudaContextScope? scope = null;
        if (GpuKernelLoader.IsCpuFallbackMode)
        {
            DeviceSmCount = 1;
        }
        else
        {
            // Throws on a driver older than the CUDA 13.0 driver before an isolated context is created
            GpuKernelLoader.EnsureInitialized();
            var isolatedContext = IntPtr.Zero;
            if (useIsolatedContext)
            {
                CudaDriverApi.cuInit(0);
                CudaDriverApi.cuDeviceGet(out var dev, 0);
                CudaException.ThrowIfError(CudaDriverApi.cuCtxCreate_v2(out isolatedContext, 0, dev));
            }

            scope = new GpuKernelLoader.CudaContextScope(isolatedContext);
            if (useIsolatedContext)
            {
                IsolatedContext = (isolatedContext, CudaModuleCache.CurrentContextId);
            }

            CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var stream, 0)); // CU_STREAM_DEFAULT
            _stream = stream;

            CudaDriverApi.cuCtxGetDevice(out var device);
            DeviceOrdinal = device;
            CudaDriverApi.cuDeviceGetAttribute(out var smCount, CudaDriverApi.CuDeviceAttribute.MultiprocessorCount,
                device);
            DeviceSmCount = smCount > 0 ? smCount : 16; // fallback if query fails
        }

        try
        {
            _manager = new DefaultGpuMemoryManager(Provider, _stream);
            if (_stream != IntPtr.Zero)
            {
                CorrectionStatus = new GpuCorrectionStatus(Provider, _stream, IsolatedContext.Handle);
            }
        }
        finally
        {
            scope?.Dispose();
        }
    }

    /// <summary>
    /// Activates the CUDA context associated with this workspace for the lifetime of the returned scope.
    /// </summary>
    /// <returns>An <see cref="IDisposable"/> token restoring the previous CUDA context upon disposal.</returns>
    public IDisposable ActivateContext() => new GpuKernelLoader.CudaContextScope(IsolatedContext.Handle);

    /// <summary>
    /// Waits for the work queued on this workspace and throws the errors that its kernels reported since the previous
    /// read of the workspace stream.
    /// </summary>
    /// <remarks>
    /// Kernels report their errors without a synchronization; GpuMath throws them at the next read of the workspace
    /// stream (a copy to the host, a comparison, a bit length). Call this method to check at a point of your choice,
    /// for example after a sequence of operations whose results stay on the device. In CPU fallback mode the operations
    /// throw at the call, and this method does nothing.
    /// </remarks>
    /// <exception cref="OverflowException">
    /// A result did not fit in the buffer the caller chose, or an unsigned result was below zero (a domain error).
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// An on-device correction did not converge, or the workspace stream is capturing a CUDA graph, which cannot wait.
    /// </exception>
    /// <exception cref="AggregateException">Both a domain error and a correction failure were reported.</exception>
    public void ThrowIfDeviceErrors()
    {
        if (GpuKernelLoader.IsCpuFallbackMode)
        {
            return;
        }

        using (ActivateContext())
        {
            if (CaptureChecks.IsCapturing(this))
            {
                throw new InvalidOperationException(
                    "The workspace stream is capturing a CUDA graph, which cannot wait for the device; check " +
                    "after the graph is launched instead.");
            }

            Provider.SynchronizeStream(Stream);
        }
    }

    /// <summary>
    /// Releases all device memory resources, temporary pooled buffers, and workspace handles held by this context.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the unmanaged resources used by the <see cref="GpuWorkspace"/> and optionally releases the managed resources.
    /// </summary>
    /// <param name="disposing"><see langword="true"/> to release both managed and unmanaged resources; <see langword="false"/> to release only unmanaged resources.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        List<Exception>? exceptions = disposing ? [] : null;

        IDisposable? contextScope = null;
        if (Engine == GpuExecutionEngine.GSharpAot)
        {
            try
            {
                contextScope = new GpuKernelLoader.CudaContextScope(IsolatedContext.Handle);
            }
            catch (CudaException ex)
            {
                // The context could not be made current: still release what can be released, and report the failure
                // with the other teardown errors (dropped on the finalizer thread, which must not throw).
                exceptions?.Add(ex);
            }
        }

        try
        {
            // Must precede every release: stream-ordered frees on a capturing stream would become nodes of the
            // discarded graph instead of releasing memory.
            AbortLeakedCapture(exceptions);
            DisposeTrackedResources(exceptions);
            // Before the memory manager, which owns the buffers of the constants.
            DisposeMember(Constants, exceptions);
            // The manager releases its buffers in stream order on _stream; DisposeEngineResources waits for those
            // frees before it destroys the stream.
            DisposeMember(_manager, exceptions);
            // Stream-ordered release of the device words; the page-locked slot goes back to the process-wide pool
            // once no read copies into it.
            DisposeMember(CorrectionStatus, exceptions);

            DisposeEngineResources(exceptions);
        }
        finally
        {
            try
            {
                contextScope?.Dispose();
            }
            catch (Exception ex)
            {
                exceptions?.Add(ex);
            }
        }

        if (exceptions is { Count: > 0 })
        {
            throw new AggregateException("One or more errors occurred while disposing GpuWorkspace.", exceptions);
        }
    }

    private void AbortLeakedCapture(List<Exception>? exceptions)
    {
        if (Engine != GpuExecutionEngine.GSharpAot || _stream == IntPtr.Zero)
        {
            return;
        }

        try
        {
            // Abort and discard an uncommitted graph of a stream abandoned in a capturing state (e.g., due to an
            // exception), to prevent cross-test / cross-task contamination
            CaptureChecks.EndLeakedCapture(_stream);
        }
        catch (Exception ex)
        {
            exceptions?.Add(ex);
        }
    }

    // Disposes one owned member and collects its error, so that the next members are still released.
    private static void DisposeMember(IDisposable? member, List<Exception>? exceptions)
    {
        try
        {
            member?.Dispose();
        }
        catch (Exception ex)
        {
            exceptions?.Add(ex);
        }
    }

    private void DisposeTrackedResources(List<Exception>? exceptions)
    {
        // Enforce safe teardown. Never let unhandled exceptions escape the finalizer thread.
        lock (_trackedResources)
        {
            foreach (var res in _trackedResources)
            {
                try
                {
                    res.Dispose();
                }
                catch (Exception ex)
                {
                    exceptions?.Add(ex);
                }
            }

            _trackedResources.Clear();
        }
    }

    private void DisposeEngineResources(List<Exception>? exceptions)
    {
        if (_stream == IntPtr.Zero)
        {
            return;
        }

        try
        {
            // The memory manager freed its buffers in stream order on _stream. A stream-ordered free still pending when
            // its stream is destroyed never returns the memory to the driver (#659), so wait for this stream (only
            // this one, not the whole device) before destroying it. A failed wait is reported, and the stream is
            // still destroyed.
            CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(_stream));
            GpuKernelLoader.ThrowIfDeviceError();
        }
        catch (Exception ex)
        {
            exceptions?.Add(ex);
        }

        try
        {
            CudaDriverApi.cuStreamDestroy(_stream);

            if (IsolatedContext.Handle != IntPtr.Zero)
            {
                GSharpKernelProvider.Instance.KernelAdvancedMath.Twiddles.Forget(IsolatedContext.Id);
                GpuKernelLoader.DestroyContext(IsolatedContext.Handle);
            }
        }
        catch (Exception ex)
        {
            exceptions?.Add(ex);
        }
    }

    /// <summary>
    /// Finalizes an instance of the <see cref="GpuWorkspace"/> class.
    /// </summary>
    ~GpuWorkspace()
    {
        Dispose(false);
    }

    /// <summary>
    /// Reads the allocation counters of <see cref="MemoryManager"/>, also after the workspace has been disposed.
    /// </summary>
    /// <returns>A snapshot of the counters; see <see cref="GpuMemoryStatistics"/>.</returns>
    internal GpuMemoryStatistics GetMemoryStatistics() => ((DefaultGpuMemoryManager)MemoryManager).GetStatistics();

    /// <summary>
    /// Rents a temporary buffer from the pool; the caller owns it and returns it with <c>Dispose</c>.
    /// </summary>
    /// <param name="numWords">The number of 32-bit words.</param>
    /// <returns>An owned <see cref="GpuBigUInt"/> whose contents are zero.</returns>
    /// <exception cref="ObjectDisposedException">The workspace has been disposed.</exception>
    internal GpuBigUInt RentTemp(int numWords)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        return new GpuBigUInt(this, MemoryManager.Allocate(numWords));
    }

    // Launch shapes and graph launch counts that the tests read, kept in their own type.
    private readonly GpuWorkspaceLaunchRecord _launchRecord = new();

    internal uint LastModPowNttBlockDim => _launchRecord.LastModPowNttBlockDim;

    internal void RecordModPowNttBlockDim(uint blockDim) => _launchRecord.RecordModPowNttBlockDim(blockDim);

    internal BigNum.Providers.Handlers.CooperativeMegaKernelLauncher.LaunchShape LastInverseSqrtMegaLaunchShape =>
        _launchRecord.LastInverseSqrtMegaLaunchShape;

    internal void RecordInverseSqrtMegaLaunchShape(uint blockDim, uint gridDim, uint sharedMemBytes) =>
        _launchRecord.RecordInverseSqrtMegaLaunchShape(blockDim, gridDim, sharedMemBytes);

    internal GpuWorkspaceLaunchRecord.LadderLaunchShapes LastInverseSqrtLadderLaunchShapes =>
        _launchRecord.LastInverseSqrtLadderLaunchShapes;

    internal void RecordInverseSqrtLadderLaunchShapes(
        BigNum.Providers.Handlers.CooperativeMegaKernelLauncher.LaunchShape singleBlock,
        BigNum.Providers.Handlers.CooperativeMegaKernelLauncher.LaunchShape? full) =>
        _launchRecord.RecordInverseSqrtLadderLaunchShapes(singleBlock, full);

    internal BigNum.Providers.Handlers.CooperativeMegaKernelLauncher.LaunchShape LastReciprocalMegaLaunchShape =>
        _launchRecord.LastReciprocalMegaLaunchShape;

    internal void RecordReciprocalMegaLaunchShape(uint blockDim, uint gridDim, uint sharedMemBytes) =>
        _launchRecord.RecordReciprocalMegaLaunchShape(blockDim, gridDim, sharedMemBytes);

    internal long ModPowGraphLaunches => _launchRecord.ModPowGraphLaunches;

    internal void CountModPowGraphLaunch() => _launchRecord.CountModPowGraphLaunch();

    internal GridWideLaunchCounts AddSubtractLaunches => _launchRecord.AddSubtract;

    internal GridWideLaunchCounts ScalarSubtractLaunches => _launchRecord.ScalarSubtract;
}



