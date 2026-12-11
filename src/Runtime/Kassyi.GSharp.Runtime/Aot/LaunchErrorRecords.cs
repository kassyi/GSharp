namespace Kassyi.GSharp.Runtime.Aot;

using System;
using System.ComponentModel;
using System.Threading;
using Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// The device error records of the launches through generated CUDA launchers, one per launch epoch.
/// </summary>
/// <remarks>
/// <para>
/// Every launch takes an epoch (<see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/>) and passes it to the kernel as
/// its hidden last parameter. A failing thread claims the record of its epoch (one of <see cref="Records"/> in pinned
/// host-mapped memory, indexed by <c>epoch % Records</c>) and writes its epoch into the abort word of the launch (an
/// array in device memory of each module), which the waiters of the same launch at a barrier that counts a fixed number
/// of arrivals (the grid barrier, an mbarrier) read to leave.
/// </para>
/// <para>
/// A launch captured into a CUDA graph runs again at every replay with the same arguments, so it owns no record and
/// records into the shared one (<see cref="DeviceErrorSlot"/>). When its kernel waits at such a barrier, it takes a
/// capture epoch (bit 31 set) whose abort word a kernel node of the graph clears before every replay.
/// </para>
/// <para>
/// A launcher that reads the record of its launch itself owns the epoch from
/// <see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/> to <see cref="ThrowIfLaunchError(uint)"/> (or
/// <see cref="ReleaseLaunchEpoch"/> when the launch fails earlier), and a stream synchronization does not take an owned
/// record (<see cref="DeviceErrorSlot.ThrowIfDeviceError"/>), so the launcher throws its own error. The record of a
/// launch that no launcher reads (a <c>Ptr</c> launch outside the checked build) is thrown by the next synchronization,
/// or by the launch that takes its record <see cref="Records"/> epochs later. The checked build's launchers neither
/// synchronize nor read a record while their stream is being captured
/// (<see cref="SynchronizeAndThrowIfLaunchError(IntPtr, uint)"/>): the synchronization after the graph launch throws
/// the error of a replay.
/// </para>
/// <para>
/// A launcher that hands back what the kernel assigned (a <c>ref</c> or <c>out</c> array parameter) also learns of a
/// failure whose record another synchronization took: when its launch recorded into the shared record, it reads the
/// launch's abort word, which no synchronization clears
/// (<see cref="ThrowIfLaunchError(uint, IntPtr, IntPtr, string)"/>).
/// </para>
/// <para>
/// Generated launchers call these members; code that launches a kernel itself does not need them.
/// </para>
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static unsafe class LaunchErrorRecords
{
    /// <summary>The number of records (<c>__GSHARP_LAUNCH_RECORDS</c> of the CUDA prelude).</summary>
    internal const uint Records = 256u;

    // The records (Prelude.cu, GSharpLaunchErrorRing)
    private static readonly int s_bytes = (int)Records * sizeof(GSharpDeviceErrorSlot);

    // The bit of the capture epochs (__GSHARP_CAPTURE_EPOCH of the CUDA prelude)
    private const uint CaptureEpochBit = 0x80000000u;

    // The kernel of each module that clears the abort word of a captured launch (Prelude.cu)
    private const string ClearCaptureAbortName = "__gsharp_clear_capture_abort";

    // The abort words of the epochs with bit 31 set (Prelude.cu, __gsharp_capture_abort), indexed by
    // epoch % (the number of words), which the host reads from the size of the global
    private const string CaptureAbortName = "__gsharp_capture_abort";

    // The message of ThrowIfLaunchError when the abort word says the launch failed and its record is gone
    internal static string FailedLaunchRecordTakenMessage(string kernel) =>
        $"G#: a thread of kernel '{kernel}' failed on the device, and its error record was taken by another " +
        "synchronization before the launcher read it (no per-launch record was free, so the launch recorded into " +
        "the shared one, where the error of another launch may also have kept it out). The launcher does not hand " +
        "back the array reference the failed launch assigned.";

    private static IntPtr s_host;
    private static ulong s_device;
    private static int s_lastEpoch;
    private static int s_lastSharedEpoch;

    // Tests: HoldEveryRecordForTest
    [ThreadStatic]
    private static bool t_holdEveryRecordForTest;

    // The epoch whose launcher reads the record of each index itself, or 0
    private static readonly uint[] s_owners = new uint[Records];

    /// <summary>The device address of the records, or 0 when they could not be allocated.</summary>
    internal static ulong DevicePointer => s_device;

    // Called under the lock of DeviceErrorSlot
    internal static void Allocate()
    {
        if (s_host != IntPtr.Zero)
        {
            return;
        }

        if (!DeviceErrorSlot.TryAllocateMapped(s_bytes, out var host, out var device, out var reason))
        {
            // [WHY] Every launch then records into the shared record of DeviceErrorSlot: an error can be thrown by
            // the synchronization of another launch
            Logger.Warning(nameof(LaunchErrorRecords),
                $"The per-launch device error records could not be allocated ({reason}); " +
                "every launch shares one record.");
            return;
        }

        s_device = device;
        Volatile.Write(ref s_host, host);
    }

    // Called under the lock of DeviceErrorSlot
    internal static void Free()
    {
        var host = Volatile.Read(ref s_host);
        if (host == IntPtr.Zero)
        {
            return;
        }

        Volatile.Write(ref s_host, IntPtr.Zero);
        s_device = 0;
        CudaDriverApi.cuMemFreeHost(host);
    }

    /// <summary>
    /// Takes the epoch of a kernel launch on <paramref name="stream"/>, which a generated launcher passes to the kernel
    /// as its hidden last parameter: the kernel records a device error under it.
    /// </summary>
    /// <param name="stream">The stream the kernel is launched on.</param>
    /// <param name="launcherConsumes">
    /// Whether the launcher reads the record of the launch itself (<see cref="ThrowIfLaunchError(uint)"/>); it then
    /// owns the epoch until it does, or until <see cref="ReleaseLaunchEpoch"/>.
    /// </param>
    /// <returns>
    /// A new nonzero epoch, or 0 when the stream is being captured into a CUDA graph.
    /// </returns>
    /// <exception cref="Exception">
    /// A device error of an earlier launch that nothing consumed is recorded where this launch would record its own:
    /// that error is thrown, before the launch.
    /// </exception>
    public static uint NextLaunchEpoch(IntPtr stream, bool launcherConsumes) =>
        NextLaunchEpoch(stream, launcherConsumes, IntPtr.Zero);

    /// <summary>
    /// Takes the epoch of a launch of a kernel that waits at a barrier counting a fixed number of arrivals (a grid
    /// barrier or an mbarrier), like <see cref="NextLaunchEpoch(IntPtr, bool)"/>. On a stream that is being captured
    /// into a CUDA graph it takes a capture epoch and launches a one-thread kernel that clears the launch's abort word
    /// on the stream, which the graph runs before the kernel at every replay.
    /// </summary>
    /// <param name="stream">The stream the kernel is launched on.</param>
    /// <param name="launcherConsumes">
    /// Whether the launcher reads the record of the launch itself (<see cref="ThrowIfLaunchError(uint)"/>).
    /// </param>
    /// <param name="barrierFunction">
    /// The function of the kernel, whose module holds the abort words of captured launches; <see cref="IntPtr.Zero"/>
    /// for a kernel that waits at no such barrier.
    /// </param>
    /// <returns>A new nonzero epoch, or 0 for a captured launch of a kernel without such a barrier.</returns>
    /// <exception cref="Exception">
    /// A device error of an earlier launch that nothing consumed is recorded where this launch would record its own:
    /// that error is thrown, before the launch.
    /// </exception>
    public static uint NextLaunchEpoch(IntPtr stream, bool launcherConsumes, IntPtr barrierFunction)
    {
        // [WHY] A captured launch keeps its arguments in the graph and runs again at every replay, so it cannot own a
        // record: it records into the shared one, which the synchronization after cuGraphLaunch reads. The waiters of
        // a barrier that counts a fixed number of arrivals need an abort word to leave when a thread failed, and the
        // word must be clear at the start of every replay: the graph gets a node in front of the kernel that clears it.
        var capturing = CudaDriverApi.cuStreamIsCapturing(stream, out var captureStatus);
        if (capturing != CUresult.CudaSuccess && barrierFunction != IntPtr.Zero)
        {
            // [WHY] Epoch 0 would leave the waiters of a failed launch waiting until the driver resets the GPU
            CudaException.ThrowIfError(capturing);
        }

        if (capturing != CUresult.CudaSuccess || captureStatus != CUstreamCaptureStatus.None)
        {
            // An invalidated capture fails the launch anyway
            return barrierFunction != IntPtr.Zero && captureStatus == CUstreamCaptureStatus.Active
                ? TakeSharedEpoch(stream, barrierFunction)
                : 0u;
        }

        var ring = (GSharpDeviceErrorSlot*)Volatile.Read(ref s_host);
        if (ring == null)
        {
            // [WHY] Without records the device writes into the shared record, but the launch still needs its own
            // abort word, so that its waiters leave on its failure and only on its own
            return TakeSharedEpoch(stream, barrierFunction);
        }

        // An epoch whose record a launcher still waits for is skipped, so that this launch neither throws nor
        // overwrites that launcher's error
        for (var attempt = 0u; attempt < Records && !t_holdEveryRecordForTest; attempt++)
        {
            var epoch = TakeEpoch();
            var index = epoch % Records;
            if (Volatile.Read(ref s_owners[index]) != 0u ||
                (launcherConsumes && Interlocked.CompareExchange(ref s_owners[index], epoch, 0u) != 0u))
            {
                continue;
            }

            if (DeviceErrorSlot.TryConsumeRecord(ring + index, DeviceErrorSlot.RecordFilter.Any(includeOwned: false),
                    out var stale))
            {
                ReleaseLaunchEpoch(epoch);
                throw GSharpErrorMapper.CreateExceptionFromSlot(in stale, innerException: null);
            }

            return epoch;
        }

        // [WHY] Every record is owned by a launcher: the launch records into the shared record, as without records,
        // and keeps an abort word of its own
        return TakeSharedEpoch(stream, barrierFunction);
    }

    // The epochs of launches that own a record in the ring: 1 to 2^31 - 1 (the epochs with bit 31 set record into the
    // shared record)
    private static uint TakeEpoch()
    {
        var epoch = unchecked((uint)Interlocked.Increment(ref s_lastEpoch)) & ~CaptureEpochBit;
        if (epoch != 0u)
        {
            return epoch;
        }

        // The counter wrapped around: the epochs come back, and so would the abort words of launches that failed
        // 2^31 epochs ago
        CudaModuleCache.ClearLaunchAbortWords();
        return TakeEpoch();
    }

    // Takes an epoch with bit 31 set: the launch records into the shared record (Prelude.cu, __gsharp_launch_record),
    // where a failing thread keeps the error of another such launch that is already there, and has its abort word in
    // __gsharp_capture_abort. A captured launch takes one, and a launch that is not captured takes one when it cannot
    // take a record of the ring. For a kernel that waits for arrivals (function is not zero) it first launches
    // __gsharp_clear_capture_abort of the function's module on the stream, which clears the epoch's word; in a capture
    // that launch becomes a node in front of the kernel. [WHY] These epochs are never released: a graph lives until its
    // owner destroys it, which the runtime does not see, and the counter wraps after 2^31 epochs, so a word can still
    // hold the same value from an earlier failed launch; the clear in front of every launch that reads the word makes
    // that harmless without clearing every module at the wrap, which a capture would not allow. The word holds the
    // full epoch, so a word that two graphs share (epochs a multiple of 4096 apart) never makes a launch leave on the
    // other's failure; only a replay of one that runs at the same time as a failed replay of the other can clear the
    // other's word.
    private static uint TakeSharedEpoch(IntPtr stream, IntPtr function)
    {
        var counter = t_sharedCounterSetForTest
            ? unchecked(++t_sharedCounterForTest)
            : unchecked((uint)Interlocked.Increment(ref s_lastSharedEpoch));
        var epoch = CaptureEpochBit | (counter & ~CaptureEpochBit);
        if (function == IntPtr.Zero)
        {
            return epoch;
        }

        CudaException.ThrowIfError(CudaDriverApi.cuFuncGetModule(out var module, function));
        if (CudaDriverApi.cuModuleGetFunction(out var clear, module, ClearCaptureAbortName) != CUresult.CudaSuccess)
        {
            // [WHY] Epoch 0 would leave the waiters of a failed launch waiting until the driver resets the GPU
            throw new InvalidOperationException(
                $"The CUDA module of the kernel has no {ClearCaptureAbortName} kernel; it was built by an older G# " +
                "compiler and cannot be captured into a CUDA graph.");
        }

        void** parameters = stackalloc void*[1];
        parameters[0] = &epoch;
        CudaException.ThrowIfError(
            CudaDriverApi.cuLaunchKernel(clear, 1, 1, 1, 1, 1, 1, 0, stream, parameters, IntPtr.Zero)
        );
        return epoch;
    }

    // Tests: SharedEpochsAfterForTest
    [ThreadStatic]
    private static bool t_sharedCounterSetForTest;
    [ThreadStatic]
    private static uint t_sharedCounterForTest;

    // Tests: the launches of the calling thread take the epochs with bit 31 set that follow <counter>, from a counter
    // of their own, so that a test can take an epoch again, as after the counter wrapped around, or one whose word
    // index it chooses, until the result is disposed. [WHY] Of the calling thread only: the epochs of other threads
    // stay unique, and none of them comes between the test's launches.
    internal static IDisposable SharedEpochsAfterForTest(uint counter)
    {
        var restored = new SharedEpochsRestored(t_sharedCounterSetForTest, t_sharedCounterForTest);
        t_sharedCounterForTest = counter;
        t_sharedCounterSetForTest = true;
        return restored;
    }

    private sealed class SharedEpochsRestored(bool wasSet, uint counter) : TestScope
    {
        protected override void Restore()
        {
            t_sharedCounterSetForTest = wasSet;
            t_sharedCounterForTest = counter;
        }
    }

    // Tests: the launches of the calling thread take an epoch with bit 31 set, as while every record is owned, until
    // the result is disposed
    internal static IDisposable HoldEveryRecordForTest()
    {
        var restored = new RecordsReleased(t_holdEveryRecordForTest);
        t_holdEveryRecordForTest = true;
        return restored;
    }

    private sealed class RecordsReleased(bool wasHeld) : TestScope
    {
        protected override void Restore() => t_holdEveryRecordForTest = wasHeld;
    }

    // Tests: BeforeSharedRecordReadForTest
    [ThreadStatic]
    private static Action<uint>? t_beforeSharedRecordReadForTest;

    // Tests: a launcher of the calling thread that reads the abort word of a launch of the shared range first runs
    // <action> with the launch's epoch, so that a test can consume the record there as another synchronization would,
    // until the result is disposed
    internal static IDisposable BeforeSharedRecordReadForTest(Action<uint> action)
    {
        var restored = new SharedRecordReadRestored(t_beforeSharedRecordReadForTest);
        t_beforeSharedRecordReadForTest = action;
        return restored;
    }

    private sealed class SharedRecordReadRestored(Action<uint>? previous) : TestScope
    {
        protected override void Restore() => t_beforeSharedRecordReadForTest = previous;
    }

    // A test scope over thread-static state: Dispose restores what the scope replaced, so that scopes nest, and only on
    // the thread that opened it, whose state it replaced
    private abstract class TestScope : IDisposable
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            if (Environment.CurrentManagedThreadId != _thread)
            {
                throw new InvalidOperationException(
                    "A LaunchErrorRecords test scope was disposed on another thread than the one that opened it.");
            }

            _disposed = true;
            Restore();
        }

        protected abstract void Restore();
    }

    /// <summary>
    /// Throws the device error that the launch with <paramref name="launchEpoch"/> recorded, if any, once the launch
    /// has completed, and ends the launcher's ownership of the epoch; the records of other launches stay for their own
    /// launchers and synchronizations. For an epoch the launcher does not own (epoch 0, a launch made without records
    /// or while every record was owned) it throws any recorded device error, like
    /// <see cref="DeviceErrorSlot.ThrowIfDeviceError"/>.
    /// </summary>
    /// <param name="launchEpoch">
    /// The epoch that <see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/> returned for the launch.
    /// </param>
    public static void ThrowIfLaunchError(uint launchEpoch)
    {
        if (TakeLaunchError(launchEpoch) is { } error)
        {
            throw error;
        }
    }

    /// <summary>
    /// Takes the device error that the launch with <paramref name="launchEpoch"/> recorded like
    /// <see cref="ThrowIfLaunchError(uint)"/>, and returns its exception instead of throwing it. A launcher of a
    /// kernel with a <c>ref</c> or <c>out</c> array parameter uses the overload with the function, which also reads the
    /// abort word, to give the caller what the kernel assigned before it failed (C# assigns through the alias at
    /// once), and throws the exception afterwards.
    /// </summary>
    /// <param name="launchEpoch">
    /// The epoch that <see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/> returned for the launch.
    /// </param>
    /// <returns>The exception of the recorded error, or <see langword="null"/> when the launch recorded none.</returns>
    public static Exception? TakeLaunchError(uint launchEpoch)
    {
        var ring = (GSharpDeviceErrorSlot*)Volatile.Read(ref s_host);
        // [WHY] Such a launch records into the shared record, where the error of another launch may already be: the
        // device keeps the first error (Prelude.cu, __gsharp_record_error), and the launcher throws it rather than
        // return partial results with no exception
        if (ring == null || !IsOwned(launchEpoch))
        {
            return DeviceErrorSlot.TakeDeviceError();
        }

        try
        {
            // A record that another launch still held when the error happened sends it to the shared record, tagged
            // with the epoch (Prelude.cu, __gsharp_record_error)
            var filter = DeviceErrorSlot.RecordFilter.Of(launchEpoch);
            if (DeviceErrorSlot.TryConsumeRecord(ring + launchEpoch % Records, filter, out var slot) ||
                DeviceErrorSlot.TryConsumeRecord(DeviceErrorSlot.SharedRecord, filter, out slot))
            {
                return GSharpErrorMapper.CreateExceptionFromSlot(in slot, innerException: null);
            }

            return null;
        }
        finally
        {
            ReleaseLaunchEpoch(launchEpoch);
        }
    }

    /// <summary>
    /// Throws the device error of the launch with <paramref name="launchEpoch"/> like
    /// <see cref="ThrowIfLaunchError(uint)"/>, and also when another synchronization took the launch's record first:
    /// for the launchers that hand back what the kernel assigned (a <c>ref</c> or <c>out</c> array parameter), which
    /// must not hand back the assignment of a failed launch.
    /// </summary>
    /// <param name="launchEpoch">
    /// The epoch that <see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/> returned for the launch, which was given
    /// <paramref name="function"/>.
    /// </param>
    /// <param name="stream">The stream of the launch, which has completed.</param>
    /// <param name="function">
    /// The function of the kernel, or <see cref="IntPtr.Zero"/> to read only the record, as
    /// <see cref="ThrowIfLaunchError(uint)"/> does.
    /// </param>
    /// <param name="kernel">The kernel as the user wrote it, for the message.</param>
    /// <exception cref="InvalidOperationException">
    /// A thread of the launch failed, and its error record was taken by another synchronization.
    /// </exception>
    public static void ThrowIfLaunchError(uint launchEpoch, IntPtr stream, IntPtr function, string kernel)
    {
        if (TakeLaunchError(launchEpoch, stream, function, kernel) is { } error)
        {
            throw error;
        }
    }

    /// <summary>
    /// Takes the device error of the launch with <paramref name="launchEpoch"/> like
    /// <see cref="ThrowIfLaunchError(uint, IntPtr, IntPtr, string)"/>, and returns its exception instead of throwing
    /// it, for the launcher of a <c>ref</c> or <c>out</c> array parameter that gives the caller what the kernel
    /// assigned before it throws the kernel's own error. When another synchronization took the record of a launch that
    /// the abort word says failed, it throws instead (<see cref="InvalidOperationException"/>): the error of the
    /// kernel is not known, and the launcher hands back nothing the launch assigned.
    /// </summary>
    /// <param name="launchEpoch">
    /// The epoch that <see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/> returned for the launch, which was given
    /// <paramref name="function"/>.
    /// </param>
    /// <param name="stream">The stream of the launch, which has completed.</param>
    /// <param name="function">The function of the kernel, or <see cref="IntPtr.Zero"/> to read only the record.</param>
    /// <param name="kernel">The kernel as the user wrote it, for the message.</param>
    /// <returns>The exception of the recorded error, or <see langword="null"/> when the launch recorded none.</returns>
    public static Exception? TakeLaunchError(uint launchEpoch, IntPtr stream, IntPtr function, string kernel)
    {
        if ((launchEpoch & CaptureEpochBit) == 0u || function == IntPtr.Zero)
        {
            return TakeLaunchError(launchEpoch);
        }

        t_beforeSharedRecordReadForTest?.Invoke(launchEpoch);

        // [WHY] Only the record of this epoch: the abort word below tells whether this launch failed, so the error of
        // another launch of the shared range stays for its own launcher or synchronization. TakeLaunchError(uint)
        // takes any record instead, because without the word it is the only sign that the launch failed when the
        // device kept another launch's error there (Prelude.cu, __gsharp_record_error)
        if (DeviceErrorSlot.TryConsumeRecord(DeviceErrorSlot.SharedRecord, DeviceErrorSlot.RecordFilter.Of(launchEpoch),
                out var slot))
        {
            return GSharpErrorMapper.CreateExceptionFromSlot(in slot, innerException: null);
        }

        if (ReadAbortWord(launchEpoch, stream, function) == launchEpoch)
        {
            throw new InvalidOperationException(FailedLaunchRecordTakenMessage(kernel));
        }

        return null;
    }

    // [WHY] An epoch with bit 31 records into the shared record, which the synchronization of any launch consumes
    // (DeviceErrorSlot.ThrowIfDeviceError), also before this launcher reads it; a device thread that finds the shared
    // record held by another such launch keeps that error and records none. Every failing thread writes the epoch
    // into the launch's abort word (Prelude.cu, __gsharp_signal_abort), and no synchronization clears it:
    // NextLaunchEpoch cleared it on the stream before the launch (TakeSharedEpoch with the function), so it holds the
    // epoch only when this launch failed. The number of words is the size of the module's global, so the index is the
    // device's (__gsharp_launch_abort_word).
    private static uint ReadAbortWord(uint epoch, IntPtr stream, IntPtr function)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuFuncGetModule(out var module, function));
        CudaException.ThrowIfError(
            CudaDriverApi.cuModuleGetGlobal_v2(out var words, out var bytes, module, CaptureAbortName)
        );
        var count = (uint)(bytes / sizeof(uint));
        if (count == 0u)
        {
            throw new InvalidOperationException($"The CUDA module of the kernel has an empty {CaptureAbortName}.");
        }

        uint word = 0u;
        CudaException.ThrowIfError(CudaDriverApi.cuMemcpyDtoHAsync_v2((IntPtr)(&word),
            words + (int)(epoch % count * sizeof(uint)), sizeof(uint), stream));
        CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(stream));
        return word;
    }

    /// <summary>
    /// Waits for the launch with <paramref name="launchEpoch"/> on <paramref name="stream"/> and throws the device
    /// error it recorded, like <see cref="SynchronizeAndThrowIfLaunchError(IntPtr, uint)"/>, and also when another
    /// synchronization took the launch's record first (<see cref="ThrowIfLaunchError(uint, IntPtr, IntPtr, string)"/>).
    /// </summary>
    /// <param name="stream">The stream of the launch.</param>
    /// <param name="launchEpoch">
    /// The epoch that <see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/> returned for the launch, which was given
    /// <paramref name="function"/>.
    /// </param>
    /// <param name="function">
    /// The function of the kernel, or <see cref="IntPtr.Zero"/> to read only the record, as
    /// <see cref="SynchronizeAndThrowIfLaunchError(IntPtr, uint)"/> does.
    /// </param>
    /// <param name="kernel">The kernel as the user wrote it, for the message.</param>
    public static void SynchronizeAndThrowIfLaunchError(IntPtr stream, uint launchEpoch, IntPtr function,
        string kernel)
    {
        if (SynchronizeAndTakeLaunchError(stream, launchEpoch, function, kernel) is { } error)
        {
            throw error;
        }
    }

    private static bool IsCapturing(IntPtr stream)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(stream, out var status));
        return status != CUstreamCaptureStatus.None;
    }

    /// <summary>
    /// Waits for the launch with <paramref name="launchEpoch"/> on <paramref name="stream"/> and throws the device
    /// error it recorded (the checked build's launchers). On a stream that is being captured into a CUDA graph the
    /// launch has not run: it does nothing, and the synchronization after the graph launch throws the error of a
    /// replay.
    /// </summary>
    /// <param name="stream">The stream of the launch.</param>
    /// <param name="launchEpoch">
    /// The epoch that <see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/> returned for the launch.
    /// </param>
    public static void SynchronizeAndThrowIfLaunchError(IntPtr stream, uint launchEpoch) =>
        SynchronizeAndThrowIfLaunchError(stream, launchEpoch, IntPtr.Zero, "");

    /// <summary>
    /// Waits for the launch like <see cref="SynchronizeAndThrowIfLaunchError(IntPtr, uint, IntPtr, string)"/> and
    /// returns the device error it recorded instead of throwing it (see
    /// <see cref="TakeLaunchError(uint, IntPtr, IntPtr, string)"/>). On a stream that is being captured it returns
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="stream">The stream of the launch.</param>
    /// <param name="launchEpoch">
    /// The epoch that <see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/> returned for the launch, which was given
    /// <paramref name="function"/>.
    /// </param>
    /// <param name="function">The function of the kernel, or <see cref="IntPtr.Zero"/> to read only the record.</param>
    /// <param name="kernel">The kernel as the user wrote it, for the message.</param>
    /// <returns>The exception of the recorded error, or <see langword="null"/>.</returns>
    public static Exception? SynchronizeAndTakeLaunchError(IntPtr stream, uint launchEpoch, IntPtr function,
        string kernel)
    {
        // [WHY] An owned epoch was taken while the stream was not capturing (NextLaunchEpoch), so only an epoch the
        // launcher does not own needs the query: a captured launch, or one that found no free record
        if (!IsOwned(launchEpoch) && IsCapturing(stream))
        {
            return null;
        }

        // [WHY] The calling thread may be capturing another stream in global or thread-local mode (or another thread
        // may capture in global mode), where the driver refuses this synchronization as a potentially unsafe call and
        // invalidates that capture; the release launcher, which does not synchronize, leaves the capture alone. The
        // synchronization and the read touch only this stream, which is not being captured, so they run in relaxed mode
        using (RelaxedCaptureMode.Enter())
        {
            CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(stream));
            return TakeLaunchError(launchEpoch, stream, function, kernel);
        }
    }

    /// <summary>
    /// Ends the launcher's ownership of <paramref name="launchEpoch"/> without reading its record, when the launch ends
    /// before <see cref="ThrowIfLaunchError(uint)"/>; a record of the launch is then thrown by the next
    /// synchronization.
    /// </summary>
    /// <param name="launchEpoch">
    /// The epoch that <see cref="NextLaunchEpoch(IntPtr, bool, IntPtr)"/> returned for the launch.
    /// </param>
    public static void ReleaseLaunchEpoch(uint launchEpoch)
    {
        if (launchEpoch != 0u)
        {
            Interlocked.CompareExchange(ref s_owners[launchEpoch % Records], 0u, launchEpoch);
        }
    }

    // Whether a launcher reads the record of epoch itself
    internal static bool IsOwned(uint epoch) => epoch != 0u && Volatile.Read(ref s_owners[epoch % Records]) == epoch;

    // Consumes a record of any epoch (with includeOwned, also one a launcher waits for)
    internal static bool TryConsumeAny(bool includeOwned, out GSharpDeviceErrorSlot slot)
    {
        slot = default;
        var ring = (GSharpDeviceErrorSlot*)Volatile.Read(ref s_host);
        if (ring == null)
        {
            return false;
        }

        var filter = DeviceErrorSlot.RecordFilter.Any(includeOwned);
        for (var i = 0u; i < Records; i++)
        {
            if (DeviceErrorSlot.TryConsumeRecord(ring + i, filter, out slot))
            {
                return true;
            }
        }

        return false;
    }

    // Tests: the record of an index, to plant a record that a device thread is still writing
    internal static GSharpDeviceErrorSlot* RecordForTest(uint index) =>
        (GSharpDeviceErrorSlot*)Volatile.Read(ref s_host) + index % Records;
}
