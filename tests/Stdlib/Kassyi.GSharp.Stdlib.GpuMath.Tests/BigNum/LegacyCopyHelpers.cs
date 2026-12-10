#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// One legacy-stream copy on another thread, started while a graph capture of the workspace is running: the thread
/// waits for <see cref="Observer"/> to see the capture, copies a device buffer to the host with the legacy stream, and
/// tells the observer it is done.
/// </summary>
internal sealed class LegacyCopyOnCapture : IDisposable
{
    private readonly ManualResetEventSlim _start = new(false);
    private readonly ManualResetEventSlim _done = new(false);
    private readonly Thread _thread;
    private readonly int[] _hostBuffer = new int[16];
    private Exception? _error;

    internal LegacyCopyOnCapture(GpuWorkspace workspace)
    {
        Observer = new LegacyCopyOnCaptureObserver(workspace, _start, _done);
        _thread = new Thread(CopyOnce);
        _thread.Start();
    }

    /// <summary>Gets the observer to set on the memory manager for the duration of the capture.</summary>
    internal LegacyCopyOnCaptureObserver Observer { get; }

    /// <summary>Gets the failure of the copy, or <see langword="null"/> when it succeeded.</summary>
    internal Exception? Error => Volatile.Read(ref _error);

    /// <summary>Lets the thread go (when no capture ever started it) and waits for it to end.</summary>
    internal void Finish()
    {
        _start.Set();
        _thread.Join();
    }

    public void Dispose()
    {
        Finish();
        _start.Dispose();
        _done.Dispose();
    }

    private void CopyOnce()
    {
        _start.Wait();
        try
        {
            using var scope = new GpuKernelLoader.CudaContextScope();
            using var deviceBuffer = new GpuBuffer<int>(16);
            deviceBuffer.CopyToHost(_hostBuffer);
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _error, ex);
        }
        finally
        {
            _done.Set();
        }
    }
}

/// <summary>
/// Starts <see cref="LegacyCopyOnCapture"/>'s copy when the first buffer is leased while the workspace is capturing (or
/// when the capturing code calls <see cref="CopyIfCapturing"/>), and waits for the copy to end before the capture goes
/// on.
/// </summary>
internal sealed class LegacyCopyOnCaptureObserver(
    GpuWorkspace workspace,
    ManualResetEventSlim start,
    ManualResetEventSlim done) : IGpuMemoryObserver
{
    private bool _fired;

    /// <summary>Gets a value indicating whether a capture was observed (the copy ran during it).</summary>
    internal bool Fired => Volatile.Read(ref _fired);

    public void Leased(IntPtr pointer, int numWords) => CopyIfCapturing();

    /// <summary>Runs the copy once, the first time this is called while the workspace is capturing.</summary>
    internal void CopyIfCapturing()
    {
        if (!_fired && CaptureChecks.IsCapturing(workspace))
        {
            Volatile.Write(ref _fired, true);
            start.Set();
            Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "Timed out waiting for thread B legacy copy.");
        }
    }

    public void Released(IntPtr pointer, int numWords)
    {
    }
}

/// <summary>
/// Legacy-stream copies of a device buffer in a loop on another thread, started with the object and stopped with
/// <see cref="Stop"/>.
/// </summary>
internal sealed class LegacyCopyLoop
{
    private readonly Thread _thread;
    private readonly int[] _hostBuffer = new int[16];
    private bool _stop;
    private int _completed;
    private int _failures;
    private Exception? _firstError;

    internal LegacyCopyLoop()
    {
        _thread = new Thread(Run);
        _thread.Start();
    }

    internal int Completed => Volatile.Read(ref _completed);

    internal int Failures => Volatile.Read(ref _failures);

    internal Exception? FirstError => Volatile.Read(ref _firstError);

    /// <summary>Asks the thread to end and waits for it.</summary>
    internal void Stop()
    {
        Volatile.Write(ref _stop, true);
        _thread.Join();
    }

    private void Run()
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        while (!Volatile.Read(ref _stop))
        {
            try
            {
                using var deviceBuffer = new GpuBuffer<int>(16);
                deviceBuffer.CopyToHost(_hostBuffer);
                Interlocked.Increment(ref _completed);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _failures);
                Interlocked.CompareExchange(ref _firstError, ex, null);
            }
        }
    }
}
