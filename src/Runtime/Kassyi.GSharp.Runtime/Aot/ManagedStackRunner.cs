using System.ComponentModel;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Runtime.Aot;

#pragma warning disable SA1402 // ManagedStackRunner and its round record live together as the stack scheduler API
/// <summary>
/// Runs a kernel's stack form once per GPU thread on pooled OS threads, stepping one thread at a time in the same
/// deterministic block and round order as the managed state-machine launcher. For generated code only.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ManagedStackRunner
{
    private const int DefaultWakeAheadCount = 8;
    private const int DefaultWorkerSpinCount = 200;
    private const string WakeAheadEnvVar = "GSHARP_TEST_STACK_WAKE_AHEAD";

    [ThreadStatic]
    private static ManagedStackLaunch? t_launch;

    // Counted per launching thread, so that a test reads only its own launches while other tests launch in parallel
    [ThreadStatic]
    private static long t_launchCount;

    [ThreadStatic]
    private static long t_lastLaunchHandOverCount;

    [ThreadStatic]
    private static long t_lastLaunchWakeAheadCount;

    // The launches of the calling thread that have started and not yet ended: more than one only while a wait of the
    // scheduler runs another launch
    [ThreadStatic]
    private static int t_activeLaunches;

    private static readonly AsyncLocal<Func<ManagedStackRound, int[]>?> s_threadOrder = new();

    /// <summary>The launches that the calling thread has run.</summary>
    internal static long LaunchCountOnThisThread => t_launchCount;

    internal static long LastLaunchHandOverCountOnThisThread => t_lastLaunchHandOverCount;

    internal static long LastLaunchWakeAheadCountOnThisThread => t_lastLaunchWakeAheadCount;

    internal static int CreatedThreadCount => ManagedStackThreadPool.Instance.CreatedThreadCount;

    internal static int IdleThreadCount => ManagedStackThreadPool.Instance.IdleThreadCount;

    internal static int AbsorbedInterruptCount => ManagedStackThreadPool.Instance.AbsorbedInterruptCount;

    // The interruptions that the scheduler of the calling thread dropped while a failed wait waited for its worker
    internal static int DiscardedInterruptsOnThisThread => t_launch?.Scheduler.DiscardedInterrupts ?? 0;

    // The block state of the calling thread, by identity only: a launch run inside a wait of another launch of the
    // thread gives the outer launch its block state back when it ends
    internal static object BlockStateOfThisThread => ManagedGpuContext.ShareBlockState();

    /// <summary>
    /// Runs <paramref name="thread"/> once per GPU thread of the launch, stepping blocks in index order and threads
    /// within each block in index order (or the order returned by <see cref="UseThreadOrder"/>) up to each block
    /// barrier. For generated code only.
    /// </summary>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory size of each block, in bytes.</param>
    /// <param name="kernelName">The kernel name as <c>Type.Method</c>, for diagnostics.</param>
    /// <param name="thread">The call of the kernel, given the linear index of the GPU thread.</param>
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void Run(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX, uint blockDimY, uint blockDimZ,
        uint sharedMemBytes, string kernelName, Action<long> thread) =>
        Run(gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, sharedMemBytes, kernelName,
            reachesWarpCollective: false, thread);

    /// <summary>
    /// Runs <paramref name="thread"/> once per GPU thread of the launch, as
    /// <see cref="Run(uint, uint, uint, uint, uint, uint, uint, string, Action{long})"/> does; the threads of a kernel
    /// that reaches a warp collective also meet there, in the rounds of the managed state-machine launcher. For
    /// generated code only.
    /// </summary>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory size of each block, in bytes.</param>
    /// <param name="kernelName">The kernel name as <c>Type.Method</c>, for diagnostics.</param>
    /// <param name="reachesWarpCollective">Whether the kernel reaches a warp collective.</param>
    /// <param name="thread">The call of the kernel, given the linear index of the GPU thread.</param>
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void Run(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX, uint blockDimY, uint blockDimZ,
        uint sharedMemBytes, string kernelName, bool reachesWarpCollective, Action<long> thread) =>
        Run(gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, sharedMemBytes, kernelName,
            reachesWarpCollective, cooperative: false, thread);

    /// <summary>
    /// Runs <paramref name="thread"/> once per GPU thread of the launch, as
    /// <see cref="Run(uint, uint, uint, uint, uint, uint, uint, string, bool, Action{long})"/> does, and runs
    /// cooperative kernels (<paramref name="cooperative"/>) in grid phases so every block meets at
    /// <c>Gpu.SyncGrid</c>. For generated code only.
    /// </summary>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory size of each block, in bytes.</param>
    /// <param name="kernelName">The kernel name as <c>Type.Method</c>, for diagnostics.</param>
    /// <param name="reachesWarpCollective">Whether the kernel reaches a warp collective.</param>
    /// <param name="cooperative">Whether the kernel is <c>[GpuKernel(Cooperative = true)]</c>.</param>
    /// <param name="thread">The call of the kernel, given the linear index of the GPU thread.</param>
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void Run(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX, uint blockDimY, uint blockDimZ,
        uint sharedMemBytes, string kernelName, bool reachesWarpCollective, bool cooperative, Action<long> thread) =>
        Run(gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, sharedMemBytes, kernelName,
            reachesWarpCollective, cooperative, ranges: default, thread);

    /// <summary>
    /// Runs <paramref name="thread"/> once per GPU thread of the launch, as
    /// <see cref="Run(uint, uint, uint, uint, uint, uint, uint, string, bool, bool, Action{long})"/> does, and hands the
    /// memory ranges that the launch has pinned for its run (the data of its array, span and reference arguments) to the
    /// race detector of the managed path. For generated code only.
    /// </summary>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory size of each block, in bytes.</param>
    /// <param name="kernelName">The kernel name as <c>Type.Method</c>, for diagnostics.</param>
    /// <param name="reachesWarpCollective">Whether the kernel reaches a warp collective.</param>
    /// <param name="cooperative">Whether the kernel is <c>[GpuKernel(Cooperative = true)]</c>.</param>
    /// <param name="ranges">The pinned ranges of the arguments, which stay where they are until this call returns.</param>
    /// <param name="thread">The call of the kernel, given the linear index of the GPU thread.</param>
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void Run(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX, uint blockDimY, uint blockDimZ,
        uint sharedMemBytes, string kernelName, bool reachesWarpCollective, bool cooperative,
        ReadOnlySpan<ManagedRaceRange> ranges, Action<long> thread)
    {
        ArgumentNullException.ThrowIfNull(thread);
        var geometry = new LaunchGeometry(gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ);
        var totalThreads = LaunchLimits.GetManagedContextCount(
            geometry.TotalBlocks, blockDimX, blockDimY, blockDimZ, kernelName);
        if (cooperative)
        {
            CooperativeStackBudget.Check(
                geometry.TotalBlocks, geometry.ThreadsPerBlock, ManagedStackThreadPool.Instance.IdleThreadCount,
                kernelName);
        }

        // [WHY] A wait of the scheduler can run another launch on the same thread (a SynchronizationContext that asks
        // for wait notification, as a UI dispatcher does, or a message pumped during the wait of an STA thread). That
        // launch gets its own launch record, worker array and block state, so that it leaves the waiting launch's
        // untouched
        var nested = t_activeLaunches > 0;
        var launch = nested ? new ManagedStackLaunch() : (t_launch ??= new ManagedStackLaunch());
        var outerState = nested ? ManagedGpuContext.SwapBlockState(new ManagedBlockState()) : null;
        launch.ReachesWarpCollective = reachesWarpCollective;
        launch.Cooperative = cooperative;
        launch.KernelName = kernelName;
        t_activeLaunches++;
        try
        {
            if (cooperative)
            {
                RunCooperativeLaunch(geometry, sharedMemBytes, kernelName, totalThreads, launch, nested, ranges, thread);
            }
            else
            {
                RunLaunch(geometry, sharedMemBytes, launch, nested, ranges, thread);
            }
        }
        finally
        {
            t_activeLaunches--;
            if (nested)
            {
                ManagedGpuContext.SwapBlockState(outerState);
            }
        }
    }

    private static void RunLaunch(in LaunchGeometry geometry, uint sharedMemBytes, ManagedStackLaunch launch,
        bool nested, ReadOnlySpan<ManagedRaceRange> ranges, Action<long> thread)
    {
        var threadsPerBlock = checked((int)geometry.ThreadsPerBlock);
        launch.Cancelled = false;
        launch.HandOverCount = 0;
        launch.WakeAheadSignalCount = 0;
        var useKernelSignalAndWait = ConfigureLaunchWaits(launch, threadsPerBlock);
        ExceptionDispatchInfo? first = null;
        ManagedStackThread[]? workers = null;
        var orderProvider = s_threadOrder.Value;
        var seen = orderProvider is not null ? new bool[threadsPerBlock] : null;
        // [WHY] Nothing that can throw sits between the start of the grid and the try that ends it
        ManagedGpuContext.InitializeGrid(checked((int)geometry.TotalBlocks), sharedMemBytes, blocksRunInPhases: false,
            ranges);
        // The grid may have begun on a state of its own (a launch of this thread was running)
        launch.State = ManagedGpuContext.ShareBlockState();
        t_launchCount++;
        try
        {
            workers = ManagedStackThreadPool.Instance.Rent(threadsPerBlock, nested, useKernelSignalAndWait);
            var schedule = new BlockSchedule(geometry, launch, workers, threadsPerBlock, orderProvider, seen);
            for (long block = 0; block < geometry.TotalBlocks; block++)
            {
                schedule.AssignBlock(block, thread);
                schedule.RunBlock(block, phase: 0, workerOffset: 0, ref first);
            }
        }
        catch (Exception) when (first is not null)
        {
            first.Throw();
        }
        finally
        {
            t_lastLaunchHandOverCount = launch.HandOverCount;
            t_lastLaunchWakeAheadCount = launch.WakeAheadSignalCount;
            try
            {
                Unwind(launch, workers, threadsPerBlock);
            }
            finally
            {
                // The scheduler took the block dimensions for the warp rendezvous; it leaves no GPU thread context
                // behind, as the state-machine launcher clears its own at the end of a launch
                if (launch.ReachesWarpCollective)
                {
                    ManagedGpuContext.ClearThreadContext();
                }
            }
        }

        first?.Throw();
    }

    private static void RunCooperativeLaunch(in LaunchGeometry geometry, uint sharedMemBytes, string kernelName,
        int totalThreads, ManagedStackLaunch launch, bool nested, ReadOnlySpan<ManagedRaceRange> ranges,
        Action<long> thread)
    {
        var totalBlocks = checked((int)geometry.TotalBlocks);
        var threadsPerBlock = checked((int)geometry.ThreadsPerBlock);
        launch.Cancelled = false;
        launch.HandOverCount = 0;
        launch.WakeAheadSignalCount = 0;
        var useKernelSignalAndWait = ConfigureLaunchWaits(launch, threadsPerBlock);
        ExceptionDispatchInfo? first = null;
        ManagedStackThread[]? workers = null;
        var orderProvider = s_threadOrder.Value;
        var seen = orderProvider is not null ? new bool[threadsPerBlock] : null;
        // [WHY] Nothing that can throw sits between the start of the grid and the try that ends it
        ManagedGpuContext.InitializeGrid(totalBlocks, sharedMemBytes, blocksRunInPhases: true, ranges);
        launch.State = ManagedGpuContext.ShareBlockState();
        t_launchCount++;
        try
        {
            if (!ManagedStackThreadPool.Instance.TryRent(
                    totalThreads, nested, useKernelSignalAndWait, out var rented, out var startedCount,
                    out var rentFailure))
            {
                throw new InsufficientMemoryException(
                    $"G#: the cooperative launch of {kernelName} needs {totalThreads} OS threads on the managed " +
                    $"CPU path, one per GPU thread, but could start only {startedCount} of {totalThreads}. " +
                    "The GPU runs the launch.",
                    rentFailure);
            }

            workers = rented;
            var schedule = new BlockSchedule(geometry, launch, workers, threadsPerBlock, orderProvider, seen);
            for (var block = 0; block < totalBlocks; block++)
            {
                schedule.AssignBlock(block, thread, block * threadsPerBlock);
            }

            var phase = 0;
            var anyBlockAtGridSync = true;
            while (anyBlockAtGridSync)
            {
                phase++;
                anyBlockAtGridSync = false;
                var firstFinishedBlock = -1;
                for (var block = 0; block < totalBlocks; block++)
                {
                    var workerOffset = block * threadsPerBlock;
                    for (var t = 0; t < threadsPerBlock; t++)
                    {
                        workers[workerOffset + t].AtGridSync = false;
                    }

                    // Only the block round loop sits inside this catch so that RepresentativeFinishedAtGridSync and
                    // BlockFinishedAtGridSync remain falsifiable if their own `first is null` guard is broken
                    try
                    {
                        schedule.RunBlock(block, phase, workerOffset, ref first);
                    }
                    catch (Exception) when (first is not null)
                    {
                        first.Throw();
                    }

                    var blockAtGridSync = false;
                    for (var t = 0; t < threadsPerBlock; t++)
                    {
                        if (workers[workerOffset + t].AtGridSync)
                        {
                            blockAtGridSync = true;
                            break;
                        }
                    }

                    if (blockAtGridSync)
                    {
                        if (first is null && workers[workerOffset].Done)
                        {
                            var coords = workers[workerOffset].Context;
                            throw ManagedGpuContext.RepresentativeFinishedAtGridSync(
                                kernelName, coords.BlockIdxX, coords.BlockIdxY, coords.BlockIdxZ);
                        }

                        anyBlockAtGridSync = true;
                    }
                    else if (firstFinishedBlock < 0)
                    {
                        firstFinishedBlock = block;
                    }
                }

                if (first is not null)
                {
                    break;
                }

                if (anyBlockAtGridSync && firstFinishedBlock >= 0)
                {
                    var dimensions = geometry.Dimensions(threadsPerBlock);
                    throw ManagedGpuContext.BlockFinishedAtGridSync(
                        kernelName, firstFinishedBlock, dimensions.GridDimX, dimensions.GridDimY);
                }
            }
        }
        finally
        {
            t_lastLaunchHandOverCount = launch.HandOverCount;
            t_lastLaunchWakeAheadCount = launch.WakeAheadSignalCount;
            try
            {
                Unwind(launch, workers, totalThreads);
            }
            finally
            {
                if (launch.ReachesWarpCollective)
                {
                    ManagedGpuContext.ClearThreadContext();
                }
            }
        }

        first?.Throw();
    }

    // [WHY] Each step runs even when the one before it throws: a failed cancellation must still return the workers and
    // end the grid, or the caller's thread keeps the grid and the pool loses the threads
    private static void Unwind(ManagedStackLaunch launch, ManagedStackThread[]? workers, int count)
    {
        try
        {
            if (workers is not null)
            {
                CancelWaiting(launch, workers, count);
            }
        }
        finally
        {
            try
            {
                if (workers is not null)
                {
                    ManagedStackThreadPool.Instance.Return(workers, count);
                }
            }
            finally
            {
                launch.Cancelled = false;
                launch.State = null;
                ManagedGpuContext.EndGrid();
            }
        }
    }

    internal static int BoundWakeAheadCount(int configuredK, int threadsPerBlock, int processorCount)
    {
        if (configuredK <= 0 || threadsPerBlock < 4)
        {
            return 0;
        }

        var processorBound = Math.Max(0, processorCount - 2);
        return Math.Min(configuredK, Math.Min(threadsPerBlock / 4, processorBound));
    }

    private static bool ConfigureLaunchWaits(ManagedStackLaunch launch, int threadsPerBlock)
    {
        var overrideK = ReadWakeAheadOverride();
        // On Windows, WaitHandle.SignalAndWait is fastest when wake-ahead is not requested via the test env var.
        // On Linux, ManualResetEventSlim avoids kernel signal-and-wait overhead and honors the tuned wake-ahead default.
        if (OperatingSystem.IsWindows() && overrideK is null)
        {
            launch.WakeAheadCount = 0;
            launch.WorkerSpinCount = 0;
            return true;
        }

        var configuredK = overrideK ?? (OperatingSystem.IsWindows() ? DefaultWakeAheadCount : 0);
        var effectiveK = BoundWakeAheadCount(configuredK, threadsPerBlock, Environment.ProcessorCount);
        launch.WakeAheadCount = effectiveK;
        launch.WorkerSpinCount = effectiveK > 0 ? DefaultWorkerSpinCount : 0;
        return false;
    }

    private static int? ReadWakeAheadOverride()
    {
        var raw = Environment.GetEnvironmentVariable(WakeAheadEnvVar);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return int.TryParse(raw.AsSpan().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
               parsed >= 0
            ? parsed
            : null;
    }

    internal static IDisposable UseThreadOrder(Func<ManagedStackRound, int[]> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var previous = s_threadOrder.Value;
        s_threadOrder.Value = order;
        return new ThreadOrderScope(previous);
    }

    private static int[] GetOrder(Func<ManagedStackRound, int[]> orderProvider, in ManagedStackRound round, bool[] seen)
    {
        var ids = orderProvider(round) ??
            throw new InvalidOperationException($"The thread order returned null for {round.ThreadCount} threads.");
        var count = round.ThreadCount;
        if (ids.Length != count)
        {
            throw new InvalidOperationException($"The thread order gave {ids.Length} ids for {count} threads.");
        }

        Array.Clear(seen, 0, count);
        foreach (var id in ids)
        {
            if ((uint)id >= (uint)count || seen[id])
            {
                throw new InvalidOperationException($"The thread order is not a permutation of 0..{count - 1}: {id}.");
            }

            seen[id] = true;
        }

        return ids;
    }

    private static void CancelWaiting(ManagedStackLaunch launch, ManagedStackThread[] workers, int count)
    {
        launch.Cancelled = true;
        ExceptionDispatchInfo? failure = null;
        for (var t = 0; t < count; t++)
        {
            var w = workers[t];
            // A worker that this launch never gave a block to (the launch failed before) has nothing to unwind, and
            // waking it would leave it without a launch
            if (w.Launch is null)
            {
                continue;
            }

            while (!w.Done)
            {
                try
                {
                    ManagedBaton.HandOver(w.Go, launch.Scheduler);
                }
                catch (Exception ex)
                {
                    // [WHY] HandOver throws only after the worker answered, so the two threads are in step: the
                    // unwinding goes on until every worker has left the kernel and can return to the pool, and the
                    // first failure is thrown after it
                    failure ??= ExceptionDispatchInfo.Capture(ex);
                }
            }

            w.Failure = null;
        }

        failure?.Throw();
    }

    // The rounds of the blocks of one launch: the scheduler gives the baton to each thread of the block in turn (in
    // index order, or the order of UseThreadOrder) until each has finished, reached the block barrier or reached a warp
    // collective, and runs the next round while a thread can go on; when none can, it releases the barrier
    private readonly struct BlockSchedule(
        LaunchGeometry geometry,
        ManagedStackLaunch launch,
        ManagedStackThread[] workers,
        int threadsPerBlock,
        Func<ManagedStackRound, int[]>? orderProvider,
        bool[]? seen)
    {
        // Gives each worker its GPU thread of <block> starting at <workerOffset>
        public void AssignBlock(long block, Action<long> thread, int workerOffset = 0)
        {
            var blockBase = block * threadsPerBlock;
            for (var t = 0; t < threadsPerBlock; t++)
            {
                var w = workers[workerOffset + t];
                var id = blockBase + t;
                w.Launch = launch;
                w.Body = thread;
                w.LinearThreadId = id;
                w.ThreadIndexInBlock = t;
                w.Context = geometry.ContextOf(id);
                w.AtBlockBarrier = false;
                w.AtGridSync = false;
                w.AtWarp = false;
                w.WarpVisitCount = 0;
                w.Done = false;
                w.Failure = null;
            }
        }

        // Runs the rounds of <block> (in <phase>, 0 when not cooperative); the first failure of a GPU thread goes to
        // <first>, and the block goes on
        public void RunBlock(long block, int phase, int workerOffset, ref ExceptionDispatchInfo? first)
        {
            var blockContext = geometry.ContextOf(block * threadsPerBlock);
            ManagedGpuContext.RaceBeginBlock(blockContext.BlockIdxX, blockContext.BlockIdxY, blockContext.BlockIdxZ,
                blockContext.BlockDimX, blockContext.BlockDimY, (int)block);
            if (launch.ReachesWarpCollective)
            {
                ManagedGpuContext.RaceEnsureWarpArrays();
                BindWarpScheduler();
                ManagedGpuContext.ResetWarpExchange();
                if (phase > 0)
                {
                    for (var t = 0; t < threadsPerBlock; t++)
                    {
                        if (workers[workerOffset + t].Done)
                        {
                            ManagedGpuContext.MarkWarpLaneExited(t);
                        }
                    }
                }
            }

            var round = 0;
            bool anyActive;
            do
            {
                round++;
                anyActive = RunRound(block, phase, round, workerOffset, ref first);
            }
            while (anyActive);
        }

        // One round, as the managed state-machine launcher runs it (ManagedFallbackEmitter.WriteManagedBarrierRounds):
        // the scheduler hands the baton to the first runnable thread of the round, each worker hands it directly to the
        // next runnable thread via ManagedStackLaunch.FindNextRunnable, and the last thread (or a failing thread)
        // hands it back to the scheduler.
        private bool RunRound(long block, int phase, int round, int workerOffset, ref ExceptionDispatchInfo? first)
        {
            var order = GetRoundOrder(block, phase, round);
            var warp = launch.ReachesWarpCollective;
            launch.BeginRound(workers, workerOffset, threadsPerBlock, order, round);

            var k = launch.FindNextRunnable(0, out var nextWorker);
            while (nextWorker is not null)
            {
                launch.CurrentOrderIndex = k;
                launch.CurrentWorker = nextWorker;
                launch.Stepped = true;
                launch.PrimeWakeAhead(k);
                launch.HandOverCount++;
                ManagedBaton.HandOver(nextWorker.Go, launch.Scheduler);

                if (warp)
                {
                    // [WHY] A launch that a wait of this step ran on the scheduler's thread left its own dimensions there
                    BindWarpScheduler();
                }

                if (launch.CurrentWorker is { } yielded)
                {
                    if (yielded.Failure is { } failure)
                    {
                        first ??= failure;
                        yielded.Failure = null;
                    }

                    ValidateYield(yielded);
                    if (warp && yielded.Done)
                    {
                        ManagedGpuContext.MarkWarpLaneExited(yielded.ThreadIndexInBlock);
                    }

                    launch.AnyActive |= !yielded.Done && !yielded.AtBlockBarrier && !yielded.AtGridSync;
                }

                if (launch.Cancelled)
                {
                    break;
                }

                k = launch.FindNextRunnable(launch.CurrentOrderIndex + 1, out nextWorker);
            }

            // [WHY] A round in which no thread ran while some wait at a warp collective means that they wait for lanes
            // that never reach the same call (#1468)
            if (warp && launch.AnyActive && !launch.Stepped)
            {
                throw ManagedGpuContext.WarpStall(threadsPerBlock);
            }

            return launch.AnyActive || ReleaseBlockBarrier(workerOffset);
        }

        // Called by the scheduler only, when no thread of the block can run. Releases the threads that wait at the block
        // barrier and returns true, or returns false when none waits there (the block's part of the phase ends).
        // [WHY] A block barrier that some threads of the block wait at while others wait at a grid sync is undefined on
        // the GPU (every thread of a block must wait at the same barrier; the grid barrier waits at __syncthreads
        // inside, which the user's barrier would pair with), so it is an error, as the semantics charter requires
        // (#2421). The threads named are the lowest of each kind in the block, so that the report does not depend on the
        // order in which the threads stopped
        private bool ReleaseBlockBarrier(int workerOffset)
        {
            ManagedStackThread? atBarrier = null;
            ManagedStackThread? atGridSync = null;
            for (var t = 0; t < threadsPerBlock; t++)
            {
                var w = workers[workerOffset + t];
                if (w.AtBlockBarrier)
                {
                    atBarrier ??= w;
                    w.AtBlockBarrier = false;
                }
                else if (w.AtGridSync)
                {
                    atGridSync ??= w;
                }
            }

            if (atBarrier is not null && atGridSync is not null)
            {
                var c = atBarrier.Context;
                throw ManagedGpuContext.BlockBarrierWhileGridSync(launch.KernelName, c.BlockIdxX, c.BlockIdxY,
                    c.BlockIdxZ, (uint)c.BlockDimX, (uint)c.BlockDimY, atBarrier.ThreadIndexInBlock,
                    atBarrier.WaitPlace, atGridSync.ThreadIndexInBlock, atGridSync.WaitPlace);
            }

            // The threads that waited at the barrier are released: what follows is ordered after what came before
            if (atBarrier is not null)
            {
                ManagedGpuContext.RaceBarrier();
            }

            return atBarrier is not null;
        }

        // The warp rendezvous reads the block dimensions of the calling thread (WarpCanRun, WarpStall): the scheduler
        // takes those of the launch, as the state-machine launcher does
        private void BindWarpScheduler()
        {
            var dimensions = geometry.Dimensions(threadsPerBlock);
            ManagedGpuContext.BlockDimX = (int)dimensions.BlockDimX;
            ManagedGpuContext.BlockDimY = (int)dimensions.BlockDimY;
            ManagedGpuContext.BlockDimZ = (int)dimensions.BlockDimZ;
        }

        private int[]? GetRoundOrder(long block, int phase, int round)
        {
            if (orderProvider is null || seen is null)
            {
                return null;
            }

            var dimensions = geometry.Dimensions(threadsPerBlock);
            var roundInfo = new ManagedStackRound(
                dimensions.GridDimX, dimensions.GridDimY, dimensions.GridDimZ,
                dimensions.BlockDimX, dimensions.BlockDimY, dimensions.BlockDimZ,
                checked((int)block), round, phase, threadsPerBlock);
            return GetOrder(orderProvider, roundInfo, seen);
        }

        private void ValidateYield(ManagedStackThread w)
        {
            if (!w.Done && !w.AtBlockBarrier && !w.AtWarp && !(launch.Cooperative && w.AtGridSync))
            {
                throw new InvalidOperationException(
                    "G#: a stack thread returned to the scheduler without finishing or reaching a block " +
                    "barrier, a grid sync or a warp collective");
            }
        }
    }

    private sealed class ThreadOrderScope(Func<ManagedStackRound, int[]>? previous) : IDisposable
    {
        public void Dispose() => s_threadOrder.Value = previous;
    }
}

internal readonly record struct ManagedStackRound(
    uint GridDimX,
    uint GridDimY,
    uint GridDimZ,
    uint BlockDimX,
    uint BlockDimY,
    uint BlockDimZ,
    int BlockIndex,
    int Round,
    int Phase,
    int ThreadCount
);
#pragma warning restore SA1402
