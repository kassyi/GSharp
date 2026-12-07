#nullable enable
using System;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

[Collection(TestCollections.DeviceExclusive)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public class ManagedStackCooperativeTests
{
    private const string BarrierPlace = "Probe.cs(1,1)";
    private const string GridPlace = "Probe.cs(2,1)";

    private const string MemoryLimitEnvVar = "GSHARP_TEST_STACK_MEMORY_LIMIT_BYTES";
    private const string ThreadLimitEnvVar = "GSHARP_TEST_STACK_THREAD_LIMIT";

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_FailureWhileOthersWaitAtGridSync_ReturnsEveryWorker()
    {
        const uint blocks = 2;
        const uint threadsPerBlock = 4;

        // Warm up the pool with 8 threads so CreatedThreadCount stays stable across launches.
        ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.CoopWarmup",
            reachesWarpCollective: false, cooperative: true, _ =>
            {
                ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
            });

        int idleBefore = ManagedStackRunner.IdleThreadCount;
        int createdBefore = ManagedStackRunner.CreatedThreadCount;

        // Thread 0 of block 0 throws before reaching SyncGrid; all other threads of block 0 wait at SyncGrid.
        // This also kills Mutant 3 (RepresentativeFinishedAtGridSync check ignoring first is null).
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.CoopFailFirst",
                reachesWarpCollective: false, cooperative: true, _ =>
                {
                    if (ManagedGpuContext.BlockIdxX == 0 && ManagedGpuContext.ThreadIdxX == 0)
                    {
                        throw new InvalidOperationException("thread 0 failed before grid sync");
                    }

                    ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
                }));

        Assert.Equal("thread 0 failed before grid sync", ex.Message);
        Assert.Equal(idleBefore, ManagedStackRunner.IdleThreadCount);

        var reached = new int[blocks * threadsPerBlock];
        ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.CoopAfterFailure",
            reachesWarpCollective: false, cooperative: true, tid =>
            {
                ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
                reached[tid] = 1;
            });

        Assert.All(reached, value => Assert.Equal(1, value));
        Assert.Equal(createdBefore, ManagedStackRunner.CreatedThreadCount);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_OverMemoryLimit_ThrowsBeforeStartingThreads()
    {
        const uint blocks = 2;
        const uint threadsPerBlock = 16; // 32 threads * 64 KiB = 2 MiB; limit 1 MiB -> half is 512 KiB
        int createdBefore = ManagedStackRunner.CreatedThreadCount;
        bool bodyRan = false;
        string? previous = Environment.GetEnvironmentVariable(MemoryLimitEnvVar);

        using (ManagedStackThreadPool.Instance.BorrowIdleThreadsForTest())
        {
            Environment.SetEnvironmentVariable(MemoryLimitEnvVar, (1024 * 1024).ToString(CultureInfo.InvariantCulture));
            try
            {
                var ex = Assert.Throws<InsufficientMemoryException>(() =>
                    ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.OverMemory",
                        reachesWarpCollective: false, cooperative: true, _ => bodyRan = true));

                Assert.Contains("Test.OverMemory", ex.Message, StringComparison.Ordinal);
                Assert.Contains("32 GPU threads", ex.Message, StringComparison.Ordinal);
                Assert.Contains("half of the free memory is the limit", ex.Message, StringComparison.Ordinal);
            }
            finally
            {
                Environment.SetEnvironmentVariable(MemoryLimitEnvVar, previous);
            }
        }

        Assert.False(bodyRan);
        Assert.Equal(createdBefore, ManagedStackRunner.CreatedThreadCount);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_ThreadStartFails_ThrowsResourceError()
    {
        const uint blocks = 2;
        const uint threadsPerBlock = 4; // 8 threads total
        const int failAtIndex = 3;
        var pool = ManagedStackThreadPool.Instance;

        using (pool.BorrowIdleThreadsForTest())
        {
            int idleBefore = pool.IdleThreadCount;
            int createdBefore = pool.CreatedThreadCount;
            bool bodyRan = false;
            ManagedStackThreadPool.BeforeThreadStartForTest = index =>
            {
                if (index == failAtIndex)
                {
                    throw new OutOfMemoryException("simulated thread start failure");
                }
            };
            try
            {
                var ex = Assert.Throws<InsufficientMemoryException>(() =>
                    ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.StartFails",
                        reachesWarpCollective: false, cooperative: true, _ => bodyRan = true));

                Assert.Contains("could start only 3 of 8", ex.Message, StringComparison.Ordinal);
                Assert.IsType<OutOfMemoryException>(ex.InnerException);
            }
            finally
            {
                ManagedStackThreadPool.BeforeThreadStartForTest = null;
            }

            Assert.False(bodyRan);
            Assert.Equal(createdBefore + failAtIndex, pool.CreatedThreadCount);
            Assert.Equal(idleBefore + failAtIndex, pool.IdleThreadCount);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_OverTheThreadLimit_ThrowsBeforeStartingThreads()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "OS thread limit pre-check applies only on Linux.");

        const uint blocks = 2;
        const uint threadsPerBlock = 8; // 16 threads; override limit 10 -> 80% is 8 (< 16 + processThreads)
        int createdBefore = ManagedStackRunner.CreatedThreadCount;
        bool bodyRan = false;
        string? previous = Environment.GetEnvironmentVariable(ThreadLimitEnvVar);

        using (ManagedStackThreadPool.Instance.BorrowIdleThreadsForTest())
        {
            Environment.SetEnvironmentVariable(ThreadLimitEnvVar, "10");
            try
            {
                var ex = Assert.Throws<InsufficientMemoryException>(() =>
                    ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.OverThreadLimit",
                        reachesWarpCollective: false, cooperative: true, _ => bodyRan = true));

                Assert.Contains("Test.OverThreadLimit", ex.Message, StringComparison.Ordinal);
                Assert.Contains("needs 16 OS threads", ex.Message, StringComparison.Ordinal);
                Assert.Contains(ThreadLimitEnvVar, ex.Message, StringComparison.Ordinal);
            }
            finally
            {
                Environment.SetEnvironmentVariable(ThreadLimitEnvVar, previous);
            }
        }

        Assert.False(bodyRan);
        Assert.Equal(createdBefore, ManagedStackRunner.CreatedThreadCount);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_RepeatedUnderMemoryLimit_ReusesIdleWorkersWithoutRefusal()
    {
        const uint blocks = 2;
        const uint threadsPerBlock = 16; // 32 threads * 64 KiB = 2 MiB; limit 1 MiB -> half is 512 KiB
        var reached = new int[blocks * threadsPerBlock];

        // The first launch leaves at least 32 idle workers in the pool
        ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.ReuseWarmup",
            reachesWarpCollective: false, cooperative: true, _ => ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace));
        Assert.True(ManagedStackRunner.IdleThreadCount >= (int)(blocks * threadsPerBlock));
        int createdBefore = ManagedStackRunner.CreatedThreadCount;
        string? previous = Environment.GetEnvironmentVariable(MemoryLimitEnvVar);

        Environment.SetEnvironmentVariable(MemoryLimitEnvVar, (1024 * 1024).ToString(CultureInfo.InvariantCulture));
        try
        {
            ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.ReuseUnderMemoryLimit",
                reachesWarpCollective: false, cooperative: true, tid =>
                {
                    ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
                    reached[tid] = 1;
                });
        }
        finally
        {
            Environment.SetEnvironmentVariable(MemoryLimitEnvVar, previous);
        }

        Assert.All(reached, static value => Assert.Equal(1, value));
        Assert.Equal(createdBefore, ManagedStackRunner.CreatedThreadCount);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_RepeatedUnderThreadLimit_ReusesIdleWorkersWithoutRefusal()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "OS thread limit pre-check applies only on Linux.");

        const uint blocks = 4;
        const uint threadsPerBlock = 250; // 1000 threads; override limit 1500 -> 80% is 1200
        var reached = new int[blocks * threadsPerBlock];

        // Without the limit, so that the first launch fits whatever the pool holds; it leaves 1000 idle workers, which
        // the process counts among its threads
        ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.ReuseThreadWarmup",
            reachesWarpCollective: false, cooperative: true, _ => ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace));
        Assert.True(ManagedStackRunner.IdleThreadCount >= (int)(blocks * threadsPerBlock));
        int createdBefore = ManagedStackRunner.CreatedThreadCount;
        string? previous = Environment.GetEnvironmentVariable(ThreadLimitEnvVar);

        Environment.SetEnvironmentVariable(ThreadLimitEnvVar, "1500");
        try
        {
            ManagedStackRunner.Run(blocks, 1, 1, threadsPerBlock, 1, 1, 0, "Test.ReuseUnderThreadLimit",
                reachesWarpCollective: false, cooperative: true, tid =>
                {
                    ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
                    reached[tid] = 1;
                });
        }
        finally
        {
            Environment.SetEnvironmentVariable(ThreadLimitEnvVar, previous);
        }

        Assert.All(reached, static value => Assert.Equal(1, value));
        Assert.Equal(createdBefore, ManagedStackRunner.CreatedThreadCount);
    }

    private static string Split(string kernel, string barrierThread, string block, string gridSyncThread) =>
        $"G#: thread {barrierThread} of block {block} of {kernel} waits at Gpu.SyncThreads at {BarrierPlace} while " +
        $"thread {gridSyncThread} of its block waits at Gpu.SyncGrid at {GridPlace}; every thread of a block must " +
        "wait at the same barrier, or the GPU may never complete the launch. Move Gpu.SyncThreads out of the branch " +
        "that depends on the thread; remove it only where Gpu.SyncGrid follows it directly";

    // Runs <body> as a cooperative launch of <gridX> x <gridY> blocks of <blockX> x <blockY> threads and returns what it
    // wrote into the array it is given
    private static int[] RunCooperative(
        string kernel, uint gridX, uint gridY, uint blockX, uint blockY, Action<long, int[]> body)
    {
        var written = new int[gridX * gridY * blockX * blockY];
        ManagedStackRunner.Run(gridX, gridY, 1, blockX, blockY, 1, 0, kernel,
            reachesWarpCollective: false, cooperative: true, tid => body(tid, written));
        return written;
    }

    private static void RunWithin(TimeSpan limit, Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        })
        {
            IsBackground = true
        };
        thread.Start();
        Assert.True(thread.Join(limit), "The launch did not end within the limit");
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    private static int[] RunMixed(string kernel, uint gridX, uint blockX, Func<bool> waitsAtBarrier, int[]? written = null)
    {
        written ??= new int[gridX * blockX];
        ManagedStackRunner.Run(gridX, 1, 1, blockX, 1, 1, 0, kernel,
            reachesWarpCollective: false, cooperative: true, tid =>
            {
                if (waitsAtBarrier())
                {
                    ManagedGpuContext.__gsharp_stack_block_barrier(BarrierPlace);
                }

                ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
                written[tid] = 1;
            });
        return written;
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_OneThreadAtBlockBarrierOthersAtGridSync_ReportsTheSplit()
    {
        var written = new int[8];

        var ex = Assert.Throws<InvalidOperationException>(() =>
            RunMixed("Test.Mixed", 2, 4, static () => ManagedGpuContext.ThreadIdxX == 0, written));

        Assert.Equal(Split("Test.Mixed", "(0,0,0)", "(0,0,0)", "(1,0,0)"), ex.Message);
        Assert.All(written, static value => Assert.Equal(0, value));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_OneThreadAtGridSyncOthersAtBlockBarrier_ReportsTheSplit()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            RunMixed("Test.MixedReverse", 2, 4, static () => ManagedGpuContext.ThreadIdxX != 0));

        Assert.Equal(Split("Test.MixedReverse", "(1,0,0)", "(0,0,0)", "(0,0,0)"), ex.Message);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_SplitInBlocksOfOneThread_CompletesAsThereIsNoSplit()
    {
        var written = RunMixed("Test.MixedSingle", 2, 1, static () => ManagedGpuContext.ThreadIdxX == 0);

        Assert.All(written, static value => Assert.Equal(1, value));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_FinishedThreadAndBlockBarrierThenGridSync_CompletesWithoutCountingTheFinished()
    {
        var written = new int[8];
        ManagedStackRunner.Run(2, 1, 1, 4, 1, 1, 0, "Test.ExitedLane",
            reachesWarpCollective: false, cooperative: true, tid =>
            {
                if (ManagedGpuContext.ThreadIdxX == 3)
                {
                    return;
                }

                ManagedGpuContext.__gsharp_stack_block_barrier(BarrierPlace);
                ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
                written[tid] = 1;
            });

        Assert.Equal([1, 1, 1, 0, 1, 1, 1, 0], written);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_SplitWithReversedThreadOrder_NamesTheLowestThreadOfEachKind()
    {
        using (ManagedStackRunner.UseThreadOrder(static _ => [3, 2, 1, 0]))
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                RunMixed("Test.MixedReverse", 2, 4, static () => ManagedGpuContext.ThreadIdxX != 0));

            Assert.Equal(Split("Test.MixedReverse", "(1,0,0)", "(0,0,0)", "(0,0,0)"), ex.Message);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_SplitThenValidLaunch_ReturnsEveryWorkerAndRunsAgain()
    {
        RunMixed("Test.MixedWarmup", 2, 4, static () => false);
        int idleBefore = ManagedStackRunner.IdleThreadCount;

        Assert.Throws<InvalidOperationException>(() =>
            RunMixed("Test.Mixed", 2, 4, static () => ManagedGpuContext.ThreadIdxX == 0));

        Assert.Equal(idleBefore, ManagedStackRunner.IdleThreadCount);
        var written = RunMixed("Test.MixedAfter", 2, 4, static () => false);
        Assert.All(written, static value => Assert.Equal(1, value));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_ThreadFailsBeforeGridSyncAndOthersSplit_ThrowsTheFailureOfTheThread()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ManagedStackRunner.Run(1, 1, 1, 4, 1, 1, 0, "Test.FailAndSplit",
                reachesWarpCollective: false, cooperative: true, _ =>
                {
                    switch (ManagedGpuContext.ThreadIdxX)
                    {
                        case 2:
                            throw new InvalidOperationException("thread 2 failed");
                        case 0:
                            ManagedGpuContext.__gsharp_stack_block_barrier(BarrierPlace);
                            break;
                    }

                    ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
                }));

        Assert.Equal("thread 2 failed", ex.Message);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_OnlyTheSecondBlockSplits_NamesThatBlockAndWritesNothing()
    {
        var written = new int[8];

        var ex = Assert.Throws<InvalidOperationException>(() =>
            RunMixed("Test.MixedSecondBlock", 2, 4,
                static () => ManagedGpuContext.BlockIdxX == 1 && ManagedGpuContext.ThreadIdxX == 0, written));

        Assert.Equal(Split("Test.MixedSecondBlock", "(0,0,0)", "(1,0,0)", "(1,0,0)"), ex.Message);
        Assert.All(written, static value => Assert.Equal(0, value));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_SplitInTwoDimensionalBlocks_NamesTheCoordinatesOfThreadAndBlock()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ManagedStackRunner.Run(1, 2, 1, 2, 2, 1, 0, "Test.Mixed2d",
                reachesWarpCollective: false, cooperative: true, _ =>
                {
                    if (ManagedGpuContext.BlockIdxY == 1 && ManagedGpuContext.ThreadIdxX == 1 &&
                        ManagedGpuContext.ThreadIdxY == 0)
                    {
                        ManagedGpuContext.__gsharp_stack_block_barrier(BarrierPlace);
                    }

                    ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
                }));

        Assert.Equal(Split("Test.Mixed2d", "(1,0,0)", "(0,1,0)", "(0,0,0)"), ex.Message);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_BlockBarrierAfterGridSyncWithFinishedThread_CompletesWithoutAStaleGridSyncMark()
    {
        // A stale grid-sync mark of the finished thread would make the scheduler wait for it forever: the launch runs on
        // its own thread and the test fails when it does not end
        int[]? written = null;
        RunWithin(TimeSpan.FromSeconds(60), () => written = RunCooperative("Test.AfterGridSync", 2, 1, 4, 1, (tid, a) =>
        {
            a[tid] = 10;
            ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
            if (ManagedGpuContext.ThreadIdxX == 3)
            {
                return;
            }

            ManagedGpuContext.__gsharp_stack_block_barrier(BarrierPlace);
            a[tid] = 20;
        }));

        Assert.NotNull(written);
        Assert.Equal([20, 20, 20, 10, 20, 20, 20, 10], written);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeLaunch_BlockBarrierInOneBlockOnly_CompletesAsEachBlockIsUniform()
    {
        var written = RunMixed("Test.UniformPerBlock", 2, 4, static () => ManagedGpuContext.BlockIdxX == 0);

        Assert.All(written, static value => Assert.Equal(1, value));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeLaunch_FirstThreadFinishedAndOthersSplit_ReportsTheSplitNotTheRepresentative()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ManagedStackRunner.Run(1, 1, 1, 4, 1, 1, 0, "Test.FinishedAndSplit",
                reachesWarpCollective: false, cooperative: true, _ =>
                {
                    switch (ManagedGpuContext.ThreadIdxX)
                    {
                        case 0:
                            return;
                        case 1:
                            ManagedGpuContext.__gsharp_stack_block_barrier(BarrierPlace);
                            break;
                    }

                    ManagedGpuContext.__gsharp_stack_grid_barrier(GridPlace);
                }));

        Assert.Equal(Split("Test.FinishedAndSplit", "(1,0,0)", "(0,0,0)", "(2,0,0)"), ex.Message);
    }
}
