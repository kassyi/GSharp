#nullable enable
using System;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Core;

public partial class GridSyncPhaseTests
{
    private const string NeverCompletes = "on the GPU the grid sync never completes";

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockFinishesBeforeGridSync_WhileOthersWait_ThrowsInvalidOperationException(bool forceManaged)
    {
        var a = new int[4 * ThreadsPerBlock];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => GridSyncPhaseKernels.LaunchBlockFinishesBeforeGridSyncKernel(
                    a,
                    gridDimX: 4,
                    blockDimX: ThreadsPerBlock
                )
            ));

        Assert.Contains(
            "G#: block (0,0,0) of GridSyncPhaseKernels.BlockFinishesBeforeGridSyncKernel finished "
                + "while other blocks wait at Gpu.SyncGrid",
            exception.Message
        );
        Assert.Contains(NeverCompletes, exception.Message);
        // No block went past the grid sync
        Assert.DoesNotContain(2, a);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void RepresentativeThreadFinishes_WhileBlockWaitsAtGridSync_ThrowsInvalidOperationException(
        bool forceManaged)
    {
        var a = new int[2 * ThreadsPerBlock];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => GridSyncPhaseKernels.LaunchRepresentativeFinishesBeforeGridSyncKernel(
                    a,
                    gridDimX: 2,
                    blockDimX: ThreadsPerBlock
                )
            ));

        Assert.Contains(
            "G#: thread (0,0,0) of block (1,0,0) of "
                + "GridSyncPhaseKernels.RepresentativeFinishesBeforeGridSyncKernel finished "
                + "while other threads of its block wait at Gpu.SyncGrid",
            exception.Message
        );
        Assert.Contains(NeverCompletes, exception.Message);
        Assert.DoesNotContain(2, a);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public void GridSync_InNonCooperativeKernel_ThrowsArgumentException(bool forceManaged, int blocks)
    {
        var a = new int[blocks * ThreadsPerBlock];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => GridSyncPhaseKernels.LaunchNotCooperativeKernel(
                    a,
                    gridDimX: (uint)blocks,
                    blockDimX: ThreadsPerBlock
                )
            ));

        Assert.Contains(
            "G#: Gpu.SyncGrid reached in GridSyncPhaseKernels.NotCooperativeKernel, "
                + "which is not [GpuKernel(Cooperative = true)]",
            exception.Message
        );
        Assert.DoesNotContain(2, a);
    }

#if GSHARP_MANAGED_STACK
    // The places are those of Gpu.SyncThreads and Gpu.SyncGrid in BarrierSplitKernels.cu.cs. Only the managed stack model
    // names the places of the barriers, so these tests are built with it (GSharpManagedBarrierModel=Stack); the other
    // CPU paths do not check the split yet
    private const string SplitFile = "BarrierSplitKernels.cu.cs";

    private static string SplitMessage(
        string kernel, string barrierThread, string block, string barrierPlace, string gridSyncThread,
        string gridSyncPlace) =>
        $"G#: thread {barrierThread} of block {block} of BarrierSplitKernels.{kernel} waits at Gpu.SyncThreads at " +
        $"{SplitFile}{barrierPlace} while thread {gridSyncThread} of its block waits at Gpu.SyncGrid at " +
        $"{SplitFile}{gridSyncPlace}; every thread of a block must wait at the same barrier, or the GPU may never " +
        "complete the launch. Move Gpu.SyncThreads out of the branch that depends on the thread; remove it only where " +
        "Gpu.SyncGrid follows it directly";

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(4)]
    [InlineData(32)]
    public void ManagedStack_BlockBarrierOfOneThreadWhileOthersWaitAtGridSync_ThrowsWithBothPlaces(int blockDim)
    {
        var a = new int[2 * blockDim];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(true, () => BarrierSplitKernels.LaunchMixedBarrierKernel(a, gridDimX: 2, blockDimX: (uint)blockDim)));

        Assert.Equal(
            SplitMessage("MixedBarrierKernel", "(0,0,0)", "(0,0,0)", "(19,33)", "(1,0,0)", "(20,9)"),
            exception.Message
        );
        Assert.DoesNotContain(1, a);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ManagedStack_BlockBarrierInDeviceFunction_NamesThePlaceInTheDeviceFunction()
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(true, () => BarrierSplitKernels.LaunchMixedBarrierInDeviceFunctionKernel(a, gridDimX: 2, blockDimX: 4)));

        Assert.Equal(
            SplitMessage("MixedBarrierInDeviceFunctionKernel", "(0,0,0)", "(0,0,0)", "(60,9)", "(1,0,0)", "(53,9)"),
            exception.Message
        );
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ManagedStack_GridSyncWithBody_NamesTheStatementOfTheGridSync()
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(true, () => BarrierSplitKernels.LaunchMixedBarrierBeforeGridSyncBodyKernel(a, gridDimX: 2, blockDimX: 4)));

        Assert.Equal(
            SplitMessage(
                "MixedBarrierBeforeGridSyncBodyKernel", "(0,0,0)", "(0,0,0)", "(68,33)", "(1,0,0)", "(69,9)"),
            exception.Message
        );
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ManagedStack_BlockBarrierInsideGridSyncBody_NamesTheBarrierInTheBodyAndTheStatement()
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(true, () => BarrierSplitKernels.LaunchMixedBarrierInGridSyncBodyKernel(a, gridDimX: 2, blockDimX: 4)));

        Assert.Equal(
            SplitMessage("MixedBarrierInGridSyncBodyKernel", "(0,0,0)", "(0,0,0)", "(84,37)", "(1,0,0)", "(81,9)"),
            exception.Message
        );
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ManagedStack_SplitInTheSecondPhase_ReportsTheSecondGridSync()
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(true, () => BarrierSplitKernels.LaunchMixedBarrierAfterGridSyncKernel(a, gridDimX: 2, blockDimX: 4)));

        Assert.Equal(
            SplitMessage("MixedBarrierAfterGridSyncKernel", "(1,0,0)", "(0,0,0)", "(31,33)", "(0,0,0)", "(32,9)"),
            exception.Message
        );
        Assert.All(a, static value => Assert.Equal(10, value));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ManagedStack_FirstThreadFinishedAndOthersSplit_ReportsTheSplitNotTheRepresentative()
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(true, () => BarrierSplitKernels.LaunchFinishedThenMixedBarrierKernel(a, gridDimX: 2, blockDimX: 4)));

        Assert.Equal(
            SplitMessage("FinishedThenMixedBarrierKernel", "(1,0,0)", "(0,0,0)", "(95,33)", "(2,0,0)", "(96,9)"),
            exception.Message
        );
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedStack_BlocksOfOneThread_CompleteAsThereIsNoSplit()
    {
        var a = new int[2];

        Run(true, () => BarrierSplitKernels.LaunchMixedBarrierKernel(a, gridDimX: 2, blockDimX: 1));

        Assert.Equal([1, 1], a);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedStack_FinishedLaneBeforeBarrierAndGridSync_WritesTheValuesOfTheOtherLanes()
    {
        var a = new int[8];

        Run(true, () => BarrierSplitKernels.LaunchExitedLaneThenBarrierKernel(a, gridDimX: 2, blockDimX: 4));

        Assert.Equal([1, 1, 1, 0, 1, 1, 1, 0], a);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedStack_EveryBlockSplit_NamesTheLowestBlock()
    {
        var a = new int[16];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(true, () => BarrierSplitKernels.LaunchBothBlocksSplitKernel(a, gridDimX: 4, blockDimX: 4)));

        Assert.Equal(
            SplitMessage("BothBlocksSplitKernel", "(0,0,0)", "(0,0,0)", "(127,33)", "(1,0,0)", "(128,9)"),
            exception.Message
        );
        Assert.All(a, static value => Assert.Equal(0, value));
    }
#endif
}
