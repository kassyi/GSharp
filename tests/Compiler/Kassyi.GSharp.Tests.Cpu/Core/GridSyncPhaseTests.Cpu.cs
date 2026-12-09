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
        AssertReportedAt(exception, forceManaged, "(0,0,0)", "(1,0,0)");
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

    // The coordinates that travel with the exception are those of the block and the thread that the text names, not those
    // of the host thread that made the report after the blocks ran. The native launcher always carries them; the managed
    // exception carries none, and when it does they must be the same
    private static void AssertReportedAt(
        InvalidOperationException exception, bool forceManaged, string thread, string block)
    {
        if (!forceManaged)
        {
            Assert.Equal(thread, exception.Data["GSharp.ThreadIndex"]);
            Assert.Equal(block, exception.Data["GSharp.BlockIndex"]);
        }
        else if (exception.Data.Contains("GSharp.BlockIndex"))
        {
            Assert.Equal(thread, exception.Data["GSharp.ThreadIndex"]);
            Assert.Equal(block, exception.Data["GSharp.BlockIndex"]);
        }
    }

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

    private string MessageOf(bool forceManaged, Action launch) =>
        Assert.Throws<InvalidOperationException>(() => Run(forceManaged, launch)).Message;

    // The two implementations of the report, the C# of the managed launcher and the C++ of the native one: each launch is
    // made on both and the texts are compared with each other, and with the constant that the stack model is tested
    // against in its own build
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void BlockBarrierWhileGridSync_NativeAndManagedLaunchers_ReportTheSameText()
    {
        var native = MessageOf(
            false, () => BarrierSplitKernels.LaunchMixedBarrierKernel(new int[8], gridDimX: 2, blockDimX: 4));
        var managed = MessageOf(
            true, () => BarrierSplitKernels.LaunchMixedBarrierKernel(new int[8], gridDimX: 2, blockDimX: 4));

        Assert.Equal(managed, native);
        Assert.Equal(s_mixedBarrierMessage, native);
    }

    // The error slot of a native launch keeps 511 bytes of a message. A report with several candidates and a long name
    // does not fit with its advice: every path leaves the advice out, so that the texts stay equal and the thread, the
    // block and both places are all there
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void BlockBarrierWhileGridSync_ReportLongerThanTheErrorSlot_LeavesTheAdviceOutOnEveryPath()
    {
        const string Kernel = "SplitWithSeveralBarriersAndGridSyncsInAKernelWithAnUnusuallyLongNameKernel";
        var native = MessageOf(
            false, () => BarrierSplitKernels.LaunchSplitWithSeveralBarriersAndGridSyncsInAKernelWithAnUnusuallyLongNameKernel(
                new int[8], gridDimX: 2, blockDimX: 4));
        var managed = MessageOf(
            true, () => BarrierSplitKernels.LaunchSplitWithSeveralBarriersAndGridSyncsInAKernelWithAnUnusuallyLongNameKernel(
                new int[8], gridDimX: 2, blockDimX: 4));

        var expected =
            $"G#: thread (0,0,0) of block (0,0,0) of BarrierSplitKernels.{Kernel} waits at Gpu.SyncThreads at " +
            $"one of 2 places, the first {Place("(173,33)")} while thread (1,0,0) of its block waits at Gpu.SyncGrid at " +
            $"one of 2 places, the first {Place("(174,9)")}";
        Assert.Equal(expected, native);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(expected) <= 511);

#if GSHARP_MANAGED_STACK
        // The managed stack model knows the places, so its text has the exact ones: it is shorter, and it keeps the
        // advice when the whole text fits the slot
        var exact =
            $"G#: thread (0,0,0) of block (0,0,0) of BarrierSplitKernels.{Kernel} waits at Gpu.SyncThreads at " +
            $"{Place("(173,33)")} while thread (1,0,0) of its block waits at Gpu.SyncGrid at {Place("(174,9)")}";
        const string Advice = "; every thread of a block must wait at the same barrier, or the GPU may never complete " +
            "the launch. Move Gpu.SyncThreads out of the branch that depends on the thread; remove it only where " +
            "Gpu.SyncGrid follows it directly";
        var withAdvice = exact + Advice;
        Assert.Equal(
            System.Text.Encoding.UTF8.GetByteCount(withAdvice) <= 511 ? withAdvice : exact, managed);
#else
        Assert.Equal(expected, managed);
#endif
    }

    // A report that does not fit the slot even without its advice is cut to the 511 bytes before the character that does
    // not fit, as the slot cuts a message; the first part, the thread and the block, stays
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void BlockBarrierWhileGridSync_ReportLongerThanTheSlotWithoutAdvice_IsCutToTheSlot()
    {
        var kernel = new string('K', 600);

        var exception = Kassyi.GSharp.Core.ManagedGpuContext.BlockBarrierWhileGridSync(
            kernel, 0, 0, 0, 4, 1, 0, "a", 1, "b");

        Assert.Equal(511, System.Text.Encoding.UTF8.GetByteCount(exception.Message));
        Assert.StartsWith("G#: thread (0,0,0) of block (0,0,0) of KKK", exception.Message);
    }

    // The lowest block is named when a block above it has a thread 0 that finished: the native launcher reports after
    // the phase, in block order, whatever the blocks that run in parallel reach first
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void SplitBelowFinishedRepresentative_NamesTheSplitOfTheLowerBlock(bool forceManaged)
    {
        var a = new int[32];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchSplitBelowFinishedRepresentativeKernel(a, gridDimX: 8, blockDimX: 4)
            ));

        Assert.Equal(
            SplitMessage(
                "SplitBelowFinishedRepresentativeKernel", "(0,0,0)", "(2,0,0)", Place("(151,54)"), "(1,0,0)",
                Place("(152,9)")),
            exception.Message
        );
        AssertReportedAt(exception, forceManaged, "(0,0,0)", "(2,0,0)");
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void FinishedRepresentativeBelowSplit_NamesTheFinishedThreadOfTheLowerBlock(bool forceManaged)
    {
        var a = new int[32];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchFinishedRepresentativeBelowSplitKernel(a, gridDimX: 8, blockDimX: 4)
            ));

        Assert.Equal(
            "G#: thread (0,0,0) of block (2,0,0) of BarrierSplitKernels.FinishedRepresentativeBelowSplitKernel "
                + "finished while other threads of its block wait at Gpu.SyncGrid; " + NeverCompletes,
            exception.Message
        );
        AssertReportedAt(exception, forceManaged, "(0,0,0)", "(2,0,0)");
    }

    // No thread of the block waits at the other barrier: the block barrier of one block, and a thread that finished
    // before the block barrier of the second phase, are not a split. A grid sync mark left from the first phase would
    // turn the second into a report
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BarrierInOneBlock_EveryBlockUniform_Completes(bool forceManaged)
    {
        var a = new int[8];

        Run(forceManaged, () => BarrierSplitKernels.LaunchBarrierInOneBlockKernel(a, gridDimX: 2, blockDimX: 4));

        Assert.Equal([1, 1, 1, 1, 1, 1, 1, 1], a);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BarrierAfterGridSyncWithFinishedLane_SecondPhase_CompletesWithoutAReport(bool forceManaged)
    {
        var a = new int[8];

        Run(
            forceManaged,
            () => BarrierSplitKernels.LaunchBarrierAfterGridSyncWithFinishedLaneKernel(a, gridDimX: 2, blockDimX: 4));

        Assert.Equal([20, 20, 20, 10, 20, 20, 20, 10], a);
    }

    // The grid is 3 by 2 blocks and a block 3 by 2 threads, so that a swapped x and y of either shows in the coordinates
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockBarrierWhileGridSync_TwoDimensionalLaunch_NamesTheCoordinatesOfTheBlockAndThreads(
        bool forceManaged)
    {
        var a = new int[36];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchSplitInOneTwoDimensionalBlockKernel(
                    a, gridDimX: 3, gridDimY: 2, blockDimX: 3, blockDimY: 2
                )
            ));

        Assert.Equal(
            SplitMessage(
                "SplitInOneTwoDimensionalBlockKernel", "(2,1,0)", "(0,1,0)", Place("(139,76)"), "(0,0,0)",
                Place("(140,9)")),
            exception.Message
        );
        AssertReportedAt(exception, forceManaged, "(2,1,0)", "(0,1,0)");
    }

    // The thread of each kind that the report names has x and y that differ here, the lowest at the grid sync (0,1,0) and
    // the block (2,1,0), so that a transposed coordinate of either shows (the test above has the barrier thread (2,1,0))
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockBarrierWhileGridSync_TwoDimensionalLaunch_NamesTheGridSyncThreadAndTheBlockWithDifferingCoordinates(
        bool forceManaged)
    {
        var a = new int[36];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Run(
                forceManaged,
                () => BarrierSplitKernels.LaunchSplitRowOfOneTwoDimensionalBlockKernel(
                    a, gridDimX: 3, gridDimY: 2, blockDimX: 3, blockDimY: 2
                )
            ));

        Assert.Equal(
            SplitMessage(
                "SplitRowOfOneTwoDimensionalBlockKernel", "(0,0,0)", "(2,1,0)", Place("(188,75)"), "(0,1,0)",
                Place("(189,9)")),
            exception.Message
        );
        AssertReportedAt(exception, forceManaged, "(0,0,0)", "(2,1,0)");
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
