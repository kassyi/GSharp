#nullable enable
using System;
using System.Linq;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;
using Kassyi.GSharp.Runtime;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// Runs the grid syncs of <see cref="GridSyncManagedKernels"/> and <see cref="GridSyncPhaseKernels"/> on CUDA and on both
/// CPU paths, native and managed (#664). The expected values are computed from the inputs, not from the kernel.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
[Collection(TestCollections.GlobalStateSequential)]
public partial class GridSyncPhaseTests : TranspilerTestBase
{
    private const int ThreadsPerBlock = 32;

    // The issue's launch (4 blocks) and more blocks than the OpenMP threads of any test machine, so that one OpenMP thread
    // runs several blocks in each phase
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    [InlineData(false, 64)]
    [InlineData(true, 64)]
    public void GlobalBarrier_NeighborThreadRead_MatchesSequentialPhaseValues(bool forceManaged, int blocks)
    {
        var threads = blocks * ThreadsPerBlock;
        var buffer = new int[threads];

        Run(forceManaged, () => GridSyncManagedKernels.LaunchGlobalBarrierKernel(buffer, gridDimX: (uint)blocks, blockDimX: ThreadsPerBlock));

        Assert.Equal(Enumerable.Range(0, threads).Select(t => (t + 1) % threads + 1), buffer);
    }

    // A block keeps its shared memory across its grid syncs, though another block may run on the same OpenMP thread in
    // between
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    [InlineData(false, 64)]
    [InlineData(true, 64)]
    public void SharedMemory_AcrossGridSyncs_PreservedByEachBlock(bool forceManaged, int blocks)
    {
        var threads = blocks * ThreadsPerBlock;
        var buffer = new int[threads];
        var output = new int[threads];

        Run(forceManaged, () => GridSyncPhaseKernels.LaunchSharedMemoryAcrossGridSyncKernel(
            buffer, output, ThreadsPerBlock, gridDimX: (uint)blocks, blockDimX: ThreadsPerBlock, sharedMemBytes: ThreadsPerBlock * sizeof(int)));

        Assert.Equal(
            Enumerable.Range(0, threads).Select(t =>
            {
                var block = t / ThreadsPerBlock;
                var local = t % ThreadsPerBlock;
                var next = (t + ThreadsPerBlock) % threads + 1;
                return next + 1000 * block + (local + 1) % ThreadsPerBlock + 2000 * block + (local + 2) % ThreadsPerBlock;
            }),
            output);
    }

    // The threads of a block reach the grid sync after different numbers of steps (a shuffle in warp 0 only): a thread
    // that arrives first waits at the grid sync until every thread of every block has arrived
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 8)]
    [InlineData(true, 8)]
    public void ThreadsReachingGridSync_AfterDifferentSteps_AllWaitForGrid(bool forceManaged, int blocks)
    {
        const int BlockSize = 64;
        var threads = blocks * BlockSize;
        var data = new int[threads];
        var output = new int[threads];

        Run(forceManaged, () => GridSyncPhaseKernels.LaunchShuffleBeforeGridSyncKernel(data, output, gridDimX: (uint)blocks, blockDimX: BlockSize));

        Assert.Equal(Enumerable.Range(0, threads).Select(g => (g + 32) % threads + 1), output);
    }

    // A lane leaves in the first phase; in the second its partners call a ballot that names it, then Warp.ActiveMask().
    // The CPU paths count the rounds from 1 again in each phase, so the exit of the first phase must not look like one of
    // the second; the GPU gives the calling lane and a subset of the others
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void LaneExitingInFirstPhase_PartnersUseWarpCollectiveInSecond_LeavesItOut(bool forceManaged, bool activeMaskOnly)
    {
        const int Blocks = 2;
        const int BlockSize = 4;
        var result = new uint[Blocks * BlockSize];

        Run(forceManaged, () =>
        {
            if (activeMaskOnly)
            {
                GridSyncPhaseKernels.LaunchLaneExitsBeforeGridSyncActiveMaskOnlyKernel(
                    result, gridDimX: Blocks, blockDimX: BlockSize);
            }
            else
            {
                GridSyncPhaseKernels.LaunchLaneExitsBeforeGridSyncKernel(result, gridDimX: Blocks, blockDimX: BlockSize);
            }
        });

        for (var i = 0; i < result.Length; i++)
        {
            var lane = i % BlockSize;
            if (lane == 3)
            {
                Assert.Equal(0u, result[i]);
            }
            else if (IsCudaDialect)
            {
                Assert.True((result[i] & (1u << lane)) != 0u && (result[i] & ~0x7u) == 0u, $"entry {i} is 0x{result[i]:X8}");
            }
            else
            {
                Assert.Equal(0x7u, result[i]);
            }
        }
    }

    // Each block is uniform (block 0 waits at a block barrier before the grid sync, the others do not): valid on the GPU,
    // so every path completes
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockBarrierInOneBlockOnly_BeforeGridSync_EveryThreadWrites(bool forceManaged)
    {
        var a = new int[8];

        Run(forceManaged, () => BarrierSplitKernels.LaunchBarrierInOneBlockKernel(a, gridDimX: 2, blockDimX: 4));

        Assert.All(a, static value => Assert.Equal(1, value));
    }

    // A thread that has finished is not counted at the block barrier of the second phase, though it waited at the grid sync
    // of the first
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockBarrierAfterGridSync_WithAFinishedLane_WritesTheValuesOfTheOtherLanes(bool forceManaged)
    {
        var a = new int[8];

        // A stale grid-sync mark of the finished lane would make the scheduler wait for it forever: the managed launch
        // runs on its own thread and the test fails when it does not end
        void Launch() => Run(forceManaged, () => BarrierSplitKernels.LaunchBarrierAfterGridSyncWithFinishedLaneKernel(a, gridDimX: 2, blockDimX: 4));
        if (forceManaged)
        {
            RunWithin(TimeSpan.FromSeconds(60), Launch);
        }
        else
        {
            Launch();
        }

        Assert.Equal([20, 20, 20, 10, 20, 20, 20, 10], a);
    }

    private static void RunWithin(TimeSpan limit, Action action)
    {
        Exception? error = null;
        var thread = new System.Threading.Thread(() =>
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
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    // The managed path exists only on the CPU dialects
    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
