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

    // The places are those of Gpu.SyncThreads and Gpu.SyncGrid in BarrierSplitKernels.cu.cs. A state machine does not
    // know which barrier a thread waits at: it names the only Gpu.SyncThreads or Gpu.SyncGrid that the kernel reaches,
    // and "one of N places, the first ..." when there are several; the managed stack model names the exact place
    private const string SplitFile = "BarrierSplitKernels.cu.cs";

    private static string Place(string lineAndColumn) => SplitFile + lineAndColumn;

    private static string SplitMessage(
        string kernel, string barrierThread, string block, string barrierPlace, string gridSyncThread,
        string gridSyncPlace) =>
        $"G#: thread {barrierThread} of block {block} of BarrierSplitKernels.{kernel} waits at Gpu.SyncThreads at " +
        $"{barrierPlace} while thread {gridSyncThread} of its block waits at Gpu.SyncGrid at " +
        $"{gridSyncPlace}; every thread of a block must wait at the same barrier, or the GPU may never " +
        "complete the launch. Move Gpu.SyncThreads out of the branch that depends on the thread; remove it only where " +
        "Gpu.SyncGrid follows it directly";

    // The report of MixedBarrierKernel with 2 blocks of 4 threads, which every path words alike
    private static readonly string s_mixedBarrierMessage =
        SplitMessage("MixedBarrierKernel", "(0,0,0)", "(0,0,0)", Place("(19,33)"), "(1,0,0)", Place("(20,9)"));

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    [InlineData(false, 32)]
    [InlineData(true, 32)]
    public void BlockBarrierOfOneThreadWhileOthersWaitAtGridSync_ThrowsWithBothPlaces(bool forceManaged, int blockDim)
    {
        var a = new int[2 * blockDim];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchMixedBarrierKernel(a, gridDimX: 2, blockDimX: (uint)blockDim)
            ));

        Assert.Equal(
            SplitMessage("MixedBarrierKernel", "(0,0,0)", "(0,0,0)", Place("(19,33)"), "(1,0,0)", Place("(20,9)")),
            exception.Message
        );
        Assert.DoesNotContain(1, a);
    }

    // The two implementations of the report, the C# of the managed launcher and the C++ of the native one, and the
    // managed stack model word it alike: one constant for every path
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockBarrierWhileGridSync_EveryCpuPath_ReportsTheSameText(bool forceManaged)
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(forceManaged, () => BarrierSplitKernels.LaunchMixedBarrierKernel(a, gridDimX: 2, blockDimX: 4)));

        Assert.Equal(s_mixedBarrierMessage, exception.Message);
    }

    // Both dimensions of the grid and of the block are in use, so that a swapped x and y shows in the coordinates
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockBarrierWhileGridSync_TwoDimensionalLaunch_NamesTheCoordinatesOfTheBlockAndThreads(
        bool forceManaged)
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchSplitInOneTwoDimensionalBlockKernel(
                    a, gridDimX: 1, gridDimY: 2, blockDimX: 2, blockDimY: 2
                )
            ));

        Assert.Equal(
            SplitMessage(
                "SplitInOneTwoDimensionalBlockKernel", "(1,0,0)", "(0,1,0)", Place("(139,76)"), "(0,0,0)",
                Place("(140,9)")),
            exception.Message
        );
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockBarrierInDeviceFunction_NamesThePlaceInTheDeviceFunction(bool forceManaged)
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchMixedBarrierInDeviceFunctionKernel(a, gridDimX: 2, blockDimX: 4)
            ));

        Assert.Equal(
            SplitMessage(
                "MixedBarrierInDeviceFunctionKernel", "(0,0,0)", "(0,0,0)", Place("(60,9)"), "(1,0,0)",
                Place("(53,9)")),
            exception.Message
        );
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void GridSyncWithBody_BlockBarrierBefore_NamesTheStatementOfTheGridSync(bool forceManaged)
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchMixedBarrierBeforeGridSyncBodyKernel(a, gridDimX: 2, blockDimX: 4)
            ));

        Assert.Equal(
            SplitMessage(
                "MixedBarrierBeforeGridSyncBodyKernel", "(0,0,0)", "(0,0,0)", Place("(68,33)"), "(1,0,0)",
                Place("(69,9)")),
            exception.Message
        );
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockBarrierInsideGridSyncBody_NamesTheBarrierInTheBodyAndTheStatement(bool forceManaged)
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchMixedBarrierInGridSyncBodyKernel(a, gridDimX: 2, blockDimX: 4)
            ));

        Assert.Equal(
            SplitMessage(
                "MixedBarrierInGridSyncBodyKernel", "(0,0,0)", "(0,0,0)", Place("(84,37)"), "(1,0,0)",
                Place("(81,9)")),
            exception.Message
        );
    }

    // The kernel reaches two Gpu.SyncGrid calls. The managed stack model names the one where the thread waits; a state
    // machine names the first and says that there are two
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void SplitInTheSecondPhase_KernelWithTwoGridSyncs_ReportsTheSecondPhase(bool forceManaged)
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchMixedBarrierAfterGridSyncKernel(a, gridDimX: 2, blockDimX: 4)
            ));

#if GSHARP_MANAGED_STACK
        var gridSyncPlace = forceManaged ? Place("(32,9)") : "one of 2 places, the first " + Place("(30,9)");
#else
        var gridSyncPlace = "one of 2 places, the first " + Place("(30,9)");
#endif
        Assert.Equal(
            SplitMessage(
                "MixedBarrierAfterGridSyncKernel", "(1,0,0)", "(0,0,0)", Place("(31,33)"), "(0,0,0)", gridSyncPlace),
            exception.Message
        );
        Assert.All(a, static value => Assert.Equal(10, value));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstThreadFinishedAndOthersSplit_ReportsTheSplitNotTheRepresentative(bool forceManaged)
    {
        var a = new int[8];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchFinishedThenMixedBarrierKernel(a, gridDimX: 2, blockDimX: 4)
            ));

        Assert.Equal(
            SplitMessage(
                "FinishedThenMixedBarrierKernel", "(1,0,0)", "(0,0,0)", Place("(95,33)"), "(2,0,0)",
                Place("(96,9)")),
            exception.Message
        );
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlocksOfOneThread_BlockBarrierAndGridSync_CompleteAsThereIsNoSplit(bool forceManaged)
    {
        var a = new int[2];

        Run(forceManaged, () => BarrierSplitKernels.LaunchMixedBarrierKernel(a, gridDimX: 2, blockDimX: 1));

        Assert.Equal([1, 1], a);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void FinishedLaneBeforeBarrierAndGridSync_WritesTheValuesOfTheOtherLanes(bool forceManaged)
    {
        var a = new int[8];

        Run(forceManaged, () => BarrierSplitKernels.LaunchExitedLaneThenBarrierKernel(a, gridDimX: 2, blockDimX: 4));

        Assert.Equal([1, 1, 1, 0, 1, 1, 1, 0], a);
    }

    // Every block is split, so each could be reported: the report names the lowest block, also where the blocks run in
    // parallel
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryBlockSplit_NamesTheLowestBlock(bool forceManaged)
    {
        var a = new int[16];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(forceManaged, () => BarrierSplitKernels.LaunchBothBlocksSplitKernel(a, gridDimX: 4, blockDimX: 4)));

        Assert.Equal(
            SplitMessage(
                "BothBlocksSplitKernel", "(0,0,0)", "(0,0,0)", Place("(127,33)"), "(1,0,0)", Place("(128,9)")),
            exception.Message
        );
        Assert.All(a, static value => Assert.Equal(0, value));
    }
}
