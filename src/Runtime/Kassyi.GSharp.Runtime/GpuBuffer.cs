
namespace Kassyi.GSharp.Runtime;

/// <summary>
/// Represents a contiguous region of device (GPU) memory strongly typed to <typeparamref name="T"/>.
/// Manages allocation and deallocation natively.
/// </summary>
/// <typeparam name="T">The unmanaged type of the elements in the buffer.</typeparam>
// ReSharper disable UnusedType.Global
// ReSharper disable UnusedMember.Global
public sealed class GpuBuffer<T> : IDisposable where T : unmanaged
{
    private const uint NonBlockingStreamFlag = 1;

    private IntPtr _devicePointer;
    private IntPtr _transferStream;
    private readonly nint _byteSize;
    private readonly IntPtr _owningContext;
    private readonly bool _isCpuFallback;
    private bool _isDisposed;

    private readonly struct ContextScope : IDisposable
    {
        private readonly bool _pushed;

        public ContextScope(IntPtr owningContext)
        {
            if (owningContext != IntPtr.Zero)
            {
                if (owningContext == GpuKernelLoader.GlobalContext)
                {
                    GpuKernelLoader.ThrowIfGlobalContextReset();
                }

                CudaException.ThrowIfError(CudaDriverApi.cuCtxPushCurrent_v2(owningContext));
                _pushed = true;
            }
            else
            {
                _pushed = false;
            }
        }

        public void Dispose()
        {
            if (_pushed)
            {
                CudaException.ThrowIfError(CudaDriverApi.cuCtxPopCurrent_v2(out _));
            }
        }
    }

    /// <summary>
    /// Gets the raw CUDA device pointer to the allocated memory.
    /// </summary>
    public IntPtr DevicePointer => _devicePointer;

    /// <summary>
    /// Gets the number of elements this buffer can hold.
    /// </summary>
    public int Length
    {
        get;
    }

    /// <summary>
    /// Returns the array argument that passes this buffer to a <c>Launch{Kernel}Ptr</c> launcher or a shadow struct
    /// field: the kernel sees an array of <see cref="Length"/> elements.
    /// </summary>
    /// <remarks>
    /// An empty buffer becomes an empty array, not a null one, as an empty C# array does. Every buffer has an allocation of
    /// its own, an empty one too, so that two buffers are two arrays on the device and one buffer is the same array in
    /// every launch, as two C# arrays compare.
    /// </remarks>
    /// <returns>The device pointer and the length of the buffer.</returns>
    /// <exception cref="ObjectDisposedException">The buffer has been disposed.</exception>
    public GSharpArrayProxy ToProxy()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return new GSharpArrayProxy(_devicePointer, Length);
    }

    /// <summary>Converts <paramref name="buffer"/> with <see cref="ToProxy"/>; <see langword="null"/> becomes a null array.</summary>
    /// <param name="buffer">The buffer to pass, or <see langword="null"/>.</param>
    public static implicit operator GSharpArrayProxy(GpuBuffer<T>? buffer) => buffer?.ToProxy() ?? default;

    /// <summary>
    /// Allocates a new device buffer capable of holding <paramref name="length"/> elements.
    /// </summary>
    /// <remarks>
    /// The buffer is allocated in the context of the calling thread's active
    /// <see cref="GpuKernelLoader.CudaContextScope"/>, or in the global context when no scope is active.
    /// </remarks>
    /// <param name="length">Number of elements.</param>
    public unsafe GpuBuffer(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        Length = length;
        var byteSize = checked((nint)length * sizeof(T));
        _byteSize = byteSize;

        // [WHY] An empty buffer is an array too: one byte gives it an address that no other buffer or array has for its
        // lifetime, so that the device compares two empty buffers as two arrays (#2600)
        var allocatedSize = Math.Max(_byteSize, 1);
        if (GpuKernelLoader.IsCpuFallbackMode)
        {
            _isCpuFallback = true;
            _owningContext = IntPtr.Zero;
            _devicePointer = Marshal.AllocHGlobal(allocatedSize);
            return;
        }

        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetCurrent(out _owningContext));
        CudaException.ThrowIfError(CudaDriverApi.cuMemAlloc_v2(out _devicePointer, allocatedSize));
    }

    /// <summary>
    /// Synchronously copies data from host memory to this device buffer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>[WHY]:</b> <c>cuMemcpyHtoD_v2</c> from pageable host memory returns once the driver has copied the source
    /// into its internal staging buffer, before the DMA to device memory finishes, and runs on the legacy null stream,
    /// which streams created with <c>CU_STREAM_NON_BLOCKING</c> are not ordered against. This method therefore stages
    /// the transfer through a pooled page-locked buffer on a non-blocking stream and waits for that stream, so the
    /// uploaded data is resident in device memory and visible to any subsequent work on the context when the call returns.
    /// </para>
    /// </remarks>
    /// <param name="source">The host memory span to copy from.</param>
    public unsafe void CopyToDevice(ReadOnlySpan<T> source)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (source.Length > Length)
        {
            throw new ArgumentException("Source span is larger than the allocated device buffer.");
        }

        if (source.Length == 0)
        {
            return;
        }

        // The byte count of a buffer of 2 GiB or more does not fit int, so it is computed in nint and the source is
        // walked through a pointer instead of a byte span.
        var byteCount = (nint)source.Length * sizeof(T);
        fixed (T* ptr = source)
        {
            if (_isCpuFallback)
            {
                Buffer.MemoryCopy(ptr, (void*)_devicePointer, _byteSize, byteCount);
                return;
            }

            using var scope = new ContextScope(_owningContext);
            UploadThroughStaging((byte*)ptr, byteCount, GetOrCreateTransferStream());
        }
    }

    private unsafe void UploadThroughStaging(byte* source, nint byteCount, IntPtr stream)
    {
        var staging = PinnedStagingPool.Rent();
        try
        {
            var destination = _devicePointer;
            var remaining = byteCount;
            while (remaining > 0)
            {
                var chunkBytes = (int)Math.Min(PinnedStagingBuffer.Size, remaining);
                new ReadOnlySpan<byte>(source, chunkBytes).CopyTo(staging.GetSpan(chunkBytes));
                CudaException.ThrowIfError(
                    CudaDriverApi.cuMemcpyHtoDAsync_v2(destination, staging.Pointer, chunkBytes, stream));
                CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(stream));
                destination += chunkBytes;
                source += chunkBytes;
                remaining -= chunkBytes;
            }
        }
        finally
        {
            staging.Release();
        }
    }

    private IntPtr GetOrCreateTransferStream()
    {
        var existing = Volatile.Read(ref _transferStream);
        if (existing != IntPtr.Zero)
        {
            return existing;
        }

        CudaException.ThrowIfError(CudaDriverApi.cuStreamCreate(out var created, NonBlockingStreamFlag));
        var prior = Interlocked.CompareExchange(ref _transferStream, created, IntPtr.Zero);
        if (prior == IntPtr.Zero)
        {
            return created;
        }

        CudaDriverApi.cuStreamDestroy(created);
        return prior;
    }

    /// <summary>
    /// Synchronously copies data from this device buffer to host memory.
    /// </summary>
    /// <param name="destination">The host memory span to copy to.</param>
    public unsafe void CopyToHost(Span<T> destination)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (destination.Length > Length)
        {
            throw new ArgumentException("Destination span is larger than the allocated device buffer.");
        }

        if (destination.Length == 0)
        {
            return;
        }

        // Computed in nint: the byte count of a buffer of 2 GiB or more does not fit int.
        var byteCount = (nint)destination.Length * sizeof(T);
        fixed (T* ptr = destination)
        {
            if (_isCpuFallback)
            {
                Buffer.MemoryCopy((void*)_devicePointer, ptr, byteCount, byteCount);
                return;
            }

            using var scope = new ContextScope(_owningContext);
            CudaException.ThrowIfError(CudaDriverApi.cuMemcpyDtoH_v2((IntPtr)ptr, _devicePointer, byteCount));
            DeviceErrorSlot.ThrowIfDeviceError();
        }
    }

    private CUresult ReleaseUnmanagedResources()
    {
        var devicePtr = Interlocked.Exchange(ref _devicePointer, IntPtr.Zero);
        if (devicePtr == IntPtr.Zero)
        {
            return CUresult.CudaSuccess;
        }

        if (_isCpuFallback)
        {
            Marshal.FreeHGlobal(devicePtr);
            return CUresult.CudaSuccess;
        }

        var stream = Interlocked.Exchange(ref _transferStream, IntPtr.Zero);
        var pushed = _owningContext != IntPtr.Zero &&
                     CudaDriverApi.cuCtxPushCurrent_v2(_owningContext) == CUresult.CudaSuccess;
        try
        {
            if (stream != IntPtr.Zero)
            {
                CudaDriverApi.cuStreamDestroy(stream);
            }

            return CudaDriverApi.cuMemFree_v2(devicePtr);
        }
        finally
        {
            if (pushed)
            {
                CudaDriverApi.cuCtxPopCurrent_v2(out _);
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        GC.SuppressFinalize(this);
        var res = ReleaseUnmanagedResources();
        CudaException.ThrowIfError(res);
    }

    /// <summary>
    /// Finalizes an instance of the <see cref="GpuBuffer{T}"/> class.
    /// </summary>
    ~GpuBuffer()
    {
        if (!_isDisposed)
        {
            _isDisposed = true;
            _ = ReleaseUnmanagedResources();
        }
    }
}
