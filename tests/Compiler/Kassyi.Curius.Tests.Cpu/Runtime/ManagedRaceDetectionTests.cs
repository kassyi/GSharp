#nullable enable
using System;
using System.Linq;
using System.Threading;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Tests.Cpu.Core;
using Kassyi.Curius.Tests.Shared.Helpers;
using static Kassyi.Curius.Tests.Cpu.Runtime.ManagedStackPoolContexts;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>
/// The managed path throws <see cref="GpuDataRaceException"/> for two threads of a block that access the same memory
/// with nothing between them that orders the accesses, and never for code that orders them
/// (<see cref="ManagedRaceDetectionKernels"/>). The state machine and the stack form run the same tests: the build
/// of the project decides which one a kernel with a barrier or a warp collective runs on.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.DeviceExclusive)]
public class ManagedRaceDetectionTests
{
    private const int Threads = 32;
    private const int OuterRounds = 2000;
    private const string KernelFile = "ManagedRaceDetectionKernels.cu.cs";

    private const string SameWarpAdvice =
        "Put Gpu.SyncWarp(mask) with both lanes in the mask between them, or Gpu.SyncThreads().";

    private const string OtherWarpAdvice = "Put Gpu.SyncThreads() between them.";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void OwnElementKernel_EachThreadItsOwnElement_RunsWithoutARace()
    {
        var a = new int[Threads];
        var b = new int[Threads];

        Quiet(() => ManagedRaceDetectionKernels.LaunchOwnElementKernel(a, b, blockDimX: Threads));

        Assert.All(a, static v => Assert.Equal(1, v));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void NeighbourAfterBarrierKernel_ReadOfTheNeighbourAfterTheBarrier_RunsWithoutARace()
    {
        var a = new int[Threads];
        var output = new int[Threads];

        Quiet(() => ManagedRaceDetectionKernels.LaunchNeighbourAfterBarrierKernel(a, output, Threads, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Threads).Select(static t => (t + 1) % Threads), output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void SharedReverseKernel_ReadOfSharedMemoryAfterTheBarrier_RunsWithoutARace()
    {
        var output = new int[Threads];

        Quiet(() => ManagedRaceDetectionKernels.LaunchSharedReverseKernel(output, Threads, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Threads).Select(static t => Threads - 1 - t), output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void WarpNeighbourKernel_ReadOfTheNeighbourLaneAfterSyncWarp_RunsWithoutARace()
    {
        var a = new int[Threads];
        var output = new int[Threads];

        Quiet(() => ManagedRaceDetectionKernels.LaunchWarpNeighbourKernel(a, output, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Threads).Select(static t => t ^ 1), output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AtomicCountKernel_UpdatesOfOneFamilyWithoutTheirResults_NeitherRaceNorDependOnTheOrder()
    {
        var a = new int[1];

        var capture = Quiet(() => ManagedRaceDetectionKernels.LaunchAtomicCountKernel(a, blockDimX: Threads));

        Assert.Equal(Threads, a[0]);
        Assert.False(Assert.Single(capture.LaunchEnds).OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AtomicSlotKernel_ResultOfTheIncrementUsedAsTheSlot_RunsWithoutARaceAndMarksTheOrder()
    {
        var count = new int[1];
        var output = new int[Threads];

        var capture = Quiet(() => ManagedRaceDetectionKernels.LaunchAtomicSlotKernel(count, output, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Threads).Order(), output.Order());
        Assert.True(Assert.Single(capture.LaunchEnds).OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void StructArgumentKernel_EachThreadItsOwnElementOfTheArrayTheStructHolds_RunsWithoutARace()
    {
        var holder = new RaceRangeHolder { Data = new int[Threads] };

        Quiet(() => ManagedRaceDetectionKernels.LaunchStructArgumentKernel(holder, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Threads), holder.Data);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void StructArgumentSameElementKernel_EveryThreadTheFirstElementOfTheHeldArray_ReportsTheField()
    {
        var holder = new RaceRangeHolder { Data = new int[Threads] };

        var race = Race(() => ManagedRaceDetectionKernels.LaunchStructArgumentSameElementKernel(holder, blockDimX: Threads));

        Assert.Contains("element 0 of p.Data (4 bytes)", race.Message, StringComparison.Ordinal);
    }

    // The setters of two properties report the whole element, which says more than they touch: not checked
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PropertyWritesKernel_TwoThreadsWriteDifferentPropertiesOfOneElement_RunsWithoutARace()
    {
        var a = new RaceDetectionPoint[1];

        Quiet(() => ManagedRaceDetectionKernels.LaunchPropertyWritesKernel(a, blockDimX: Threads));

        Assert.Equal((1, 2), (a[0].X, a[0].Y));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void FieldWritesKernel_TwoThreadsWriteTheSameFieldOfOneElement_ReportsTheRace()
    {
        var a = new RaceDetectionPoint[1];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchFieldWritesKernel(a, blockDimX: Threads));

        Assert.Contains("write at " + KernelFile, race.Message, StringComparison.Ordinal);
        AssertThreadsInOrder(race, "(0, 0, 0)", "(1, 0, 0)");
    }

    // The set accessor reports its receiver as a whole, which the detector does not check (a property of a struct says more
    // than the accessor touches): setting properties of elements, one thread each, is no race
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ReadonlySetterOfOwnElementKernel_EachThreadSetsAPropertyOfItsOwnElement_RunsWithoutARace()
    {
        var a = new RaceReadonlySetterPoint[2];
        a[0].Sink = new int[1];
        a[1].Sink = new int[1];

        Quiet(() => ManagedRaceDetectionKernels.LaunchReadonlySetterOfOwnElementKernel(a, blockDimX: Threads));

        Assert.Equal((1, 2), (a[0].Sink[0], a[1].Sink[0]));
    }

    // A volatile field is not a plain access on the GPU: the detector does not check it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void VolatileWriteKernel_EveryThreadWritesTheVolatileField_RunsWithoutARace()
    {
        var a = new RaceVolatileCell[1];

        Quiet(() => ManagedRaceDetectionKernels.LaunchVolatileWriteKernel(a, blockDimX: Threads));

        Assert.InRange(a[0].Value, 0, Threads - 1);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CooperativePhasesKernel_ReadOfAnotherBlockAfterTheGridSync_RunsWithoutARace()
    {
        const int blocks = 2;
        var a = new int[blocks * Threads];
        var output = new int[blocks * Threads];

        Quiet(() => ManagedRaceDetectionKernels.LaunchCooperativePhasesKernel(a, output, gridDimX: (uint)blocks, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, blocks * Threads).Select(static g => (g + Threads) % (blocks * Threads)), output);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeSharedRaceBeforeSyncKernel_EveryThreadWritesTheFirstElement_ReportsTheRace(int blocks)
    {
        var output = new int[blocks * Threads];

        var race = Race(() =>
            ManagedRaceDetectionKernels.LaunchCooperativeSharedRaceBeforeSyncKernel(output, gridDimX: (uint)blocks, blockDimX: Threads));

        Assert.Contains("byte 0 of shared memory region #1 (4 bytes)", race.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeSharedRaceAfterSyncKernel_EveryThreadWritesTheFirstElementAfterTheGridSync_ReportsTheRace(int blocks)
    {
        var output = new int[blocks * Threads];

        var race = Race(() =>
            ManagedRaceDetectionKernels.LaunchCooperativeSharedRaceAfterSyncKernel(output, gridDimX: (uint)blocks, blockDimX: Threads));

        Assert.Contains("byte 0 of shared memory region #1 (4 bytes)", race.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeDynamicSharedRaceAfterSyncKernel_EveryThreadWritesTheFirstElementAfterTheGridSync_ReportsTheRace(int blocks)
    {
        const int count = Threads;
        var output = new int[blocks * Threads];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchCooperativeDynamicSharedRaceAfterSyncKernel(
            output, count, gridDimX: (uint)blocks, blockDimX: Threads, sharedMemBytes: count * sizeof(int)));

        Assert.Contains("byte 0 of shared memory region #1 (4 bytes)", race.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [Scenario(TestScenario.HappyPath)]
    public void CooperativeSharedOrderedAfterSyncKernel_BarrierOrdersTheNeighbourRead_RunsWithoutARace(int blocks)
    {
        var output = new int[blocks * Threads];

        Quiet(() =>
            ManagedRaceDetectionKernels.LaunchCooperativeSharedOrderedAfterSyncKernel(output, gridDimX: (uint)blocks, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, blocks * Threads).Select(static g => (g % Threads + 1) % Threads + 1), output);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CooperativeRacingKernel_EveryThreadOfABlockWritesTheElementOfTheBlock_ReportsTheRace()
    {
        var a = new int[2];
        var output = new int[2 * Threads];

        var race = Race(() =>
            ManagedRaceDetectionKernels.LaunchCooperativeRacingKernel(a, output, gridDimX: 2, blockDimX: Threads));

        Assert.Contains("element 0 of a (4 bytes)", race.Message, StringComparison.Ordinal);
    }

    // CUDA gives a shuffle no memory ordering: the lane that reads has no order with the lane that wrote
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ShuffleThenReadKernel_ShuffleBetweenTheWriteAndTheRead_ReportsTheRaceOfOneWarp()
    {
        var a = new int[1];
        var output = new int[Threads];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchShuffleThenReadKernel(a, output, blockDimX: Threads));

        AssertAccesses(race, "write", "read");
        Assert.Contains(SameWarpAdvice, race.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskThenReadKernel_ActiveMaskBetweenTheWriteAndTheRead_ReportsTheRace()
    {
        var a = new int[1];
        var output = new int[Threads];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchActiveMaskThenReadKernel(a, output, blockDimX: Threads));

        AssertAccesses(race, "write", "read");
    }

    // A lane that exited never arrived at the Gpu.SyncWarp that names it, so its write is not ordered before the read
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ExitedLaneWriteKernel_WriteOfALaneThatLeavesBeforeTheSyncWarp_ReportsTheRace()
    {
        var a = new int[1];
        var output = new int[1];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchExitedLaneWriteKernel(a, output, blockDimX: Threads));

        AssertAccesses(race, "read", "write");
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void AliasedArgumentsKernel_TheSameArrayPassedTwice_ReportsTheRaceOnlyThen(bool aliased)
    {
        var a = new int[1];
        var other = new int[1];
        var output = new int[2];
        var source = aliased ? a : other;

        if (aliased)
        {
            var race = Race(() => ManagedRaceDetectionKernels.LaunchAliasedArgumentsKernel(a, source, output, blockDimX: Threads));
            AssertAccesses(race, "write", "read");
        }
        else
        {
            Quiet(() => ManagedRaceDetectionKernels.LaunchAliasedArgumentsKernel(a, source, output, blockDimX: Threads));
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SameValueWriteKernel_EveryThreadWritesTheSameValue_ReportsTheRaceAndNamesExchange()
    {
        var a = new int[1];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchSameValueWriteKernel(a, blockDimX: Threads));

        AssertAccesses(race, "write", "write");
        Assert.Contains("Interlocked.Exchange", race.Message, StringComparison.Ordinal);
    }

    // The same element written in a kernel that waits at a barrier (the stack form runs it), and in one that does not
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThenBarrierKernel_EveryThreadWritesTheSameElement_ReportsTheRace()
    {
        var a = new int[1];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchWriteThenBarrierKernel(a, blockDimX: Threads));

        AssertAccesses(race, "write", "write");
    }

    // The detector looks at one block at a time: two blocks that write one element are not reported, whichever threads of
    // the blocks write it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void OtherBlockWriteKernel_TwoBlocksWriteOneElement_IsNotReported()
    {
        var a = new int[1];

        Quiet(() => ManagedRaceDetectionKernels.LaunchOtherBlockWriteKernel(a, gridDimX: 2, blockDimX: 4));

        Assert.NotEqual(0, a[0]);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void SpanWriteKernel_EveryThreadWritesTheFirstElementOfASpan_ReportsTheRace(bool withBarrier)
    {
        var s = new int[1];

        var race = Race(() =>
        {
            if (withBarrier)
            {
                ManagedRaceDetectionKernels.LaunchSpanWriteBarrierKernel(s, blockDimX: Threads);
            }
            else
            {
                ManagedRaceDetectionKernels.LaunchSpanWriteKernel(s, blockDimX: Threads);
            }
        });

        Assert.Contains("element 0 of s (4 bytes)", race.Message, StringComparison.Ordinal);
    }

    // A block of the device heap that is freed and taken again by the next thread is a new memory, not the old one
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HeapReuseKernel_BlockFreedAndTakenAgainByTheNextThread_RunsWithoutARace()
    {
        var output = new int[Threads];

        Quiet(() => ManagedRaceDetectionKernels.LaunchHeapReuseKernel(output, blockDimX: Threads));

        Assert.Equal(Enumerable.Range(0, Threads), output);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void SameElementKernel_32ThreadsOfOneWarp_ReportsTheTwoWritesInThreadOrder()
    {
        var a = new int[1];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchSameElementKernel(a, blockDimX: Threads));

        Assert.StartsWith("Curius: data race on element 0 of a (4 bytes) in block (0, 0, 0):", race.Message,
            StringComparison.Ordinal);
        AssertAccesses(race, "write", "write");
        AssertThreadsInOrder(race, "(0, 0, 0)", "(1, 0, 0)");
        Assert.Contains("SameElementKernel by thread (0, 0, 0)", race.Message, StringComparison.Ordinal);
        Assert.Contains("(warp 0, lane 0)", race.Message, StringComparison.Ordinal);
        Assert.Contains(SameWarpAdvice, race.Message, StringComparison.Ordinal);
        Assert.Contains("If both threads update the location, use an atomic operation", race.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherWarpAdvice, race.Message, StringComparison.Ordinal);
        Assert.Equal(0, ManagedRaceProbe.AttributedThreadOf(race));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void WriteFromTwoWarpsKernel_ThreadsOfTwoWarpsWriteOneElement_NamesTheBarrierInThreadOrder()
    {
        var a = new int[1];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchWriteFromTwoWarpsKernel(a, blockDimX: 2 * Threads));

        AssertThreadsInOrder(race, "(0, 0, 0)", "(32, 0, 0)");
        Assert.Contains("(warp 0, lane 0)", race.Message, StringComparison.Ordinal);
        Assert.Contains("(warp 1, lane 0)", race.Message, StringComparison.Ordinal);
        Assert.Contains(OtherWarpAdvice, race.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Gpu.SyncWarp(mask)", race.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void AtomicThenReadKernel_PlainReadOfAnElementThatAnotherThreadUpdatesAtomically_NamesTheAtomicAccess()
    {
        var a = new int[1];
        var output = new int[2];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchAtomicThenReadKernel(a, output, blockDimX: Threads));

        AssertAccesses(race, "atomic Add", "read");
        Assert.Contains("Or make the other access atomic as well", race.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void SharedSameElementKernel_EveryThreadWritesTheFirstElementOfSharedMemory_NamesSharedMemory()
    {
        var output = new int[Threads];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchSharedSameElementKernel(output, blockDimX: Threads));

        Assert.Contains("of shared memory region #1 (4 bytes)", race.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void DeviceFunctionWriteKernel_WriteInADeviceFunction_NamesTheDeviceFunction()
    {
        var a = new int[1];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchDeviceFunctionWriteKernel(a, blockDimX: Threads));

        Assert.Contains("StoreFirst", race.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("DeviceFunctionWriteKernel", race.Message, StringComparison.Ordinal);
    }

    // The launch reports the failure that happened first: thread 3 divides by zero before threads 5 and 6 race
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void DivideThenRaceKernel_ThreadDividesByZeroBeforeTwoThreadsRace_FailsWithTheDivision()
    {
        var a = new int[Threads];
        var zero = new int[1];

        var ex = Record.Exception(() =>
            ManagedKernelRun.Run(() => ManagedRaceDetectionKernels.LaunchDivideThenRaceKernel(a, zero, blockDimX: Threads)));

        Assert.IsType<DivideByZeroException>(ex);
    }

    // The write of the value of a call that waits is made after the barrier, so the reads before it do not race with it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void WaitingWriteKernel_ReadsBeforeTheBarrierThatTheValueWaitsAt_RunWithoutARace()
    {
        var cells = new RaceCell[1];
        var output = new int[Threads];

        Quiet(() => ManagedRaceDetectionKernels.LaunchWaitingWriteKernel(cells, output, blockDimX: Threads));

        Assert.Equal(2, cells[0].Value);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void WaitingWriteRaceKernel_ReadsAfterTheBarrierOfTheWriteItself_ReportsTheRace()
    {
        var cells = new RaceCell[1];
        var output = new int[Threads];

        var race = Race(() => ManagedRaceDetectionKernels.LaunchWaitingWriteRaceKernel(cells, output, blockDimX: Threads));

        AssertAccesses(race, "write", "read");
    }

    // A compound assignment whose value waits reports before the wait: not checked, so the reads before the barrier of
    // the other threads are not a race
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void WaitingCompoundKernel_CompoundAssignmentThatWaitsForItsValue_RunsWithoutARace()
    {
        var cells = new RaceCell[1];
        var output = new int[Threads];

        Quiet(() => ManagedRaceDetectionKernels.LaunchWaitingCompoundKernel(cells, output, blockDimX: Threads));

        Assert.Equal(2, cells[0].Value);
    }

    // The two accesses of a report, in the order of their threads: "<kind> at <file>(<line>,<column>) in <member> by thread"
    private static void AssertAccesses(GpuDataRaceException race, string first, string second)
    {
        Assert.StartsWith($"  {first} at {KernelFile}(", GetLine(race.Message, 1), StringComparison.Ordinal);
        Assert.StartsWith($"  {second} at {KernelFile}(", GetLine(race.Message, 2), StringComparison.Ordinal);
    }

    private static string GetLine(string message, int index)
    {
        var line = 0;
        foreach (var text in message.AsSpan().EnumerateLines())
        {
            if (line++ == index)
            {
                return text.ToString();
            }
        }

        return string.Empty;
    }

    private static void AssertThreadsInOrder(GpuDataRaceException race, string first, string second)
    {
        var firstAt = race.Message.IndexOf("by thread " + first, StringComparison.Ordinal);
        var secondAt = race.Message.IndexOf("by thread " + second, StringComparison.Ordinal);
        Assert.True(firstAt >= 0 && secondAt > firstAt, race.Message);
    }
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void LateRaceAfterBarriersKernel_RacingLaunchThenCleanLaunchThenRacingLaunch_EachGetsItsOwnVerdict()
    {
        var a = new int[Threads];
        var counts = new int[Threads];
        Exception? first = null;
        Exception? second = null;

        ManagedKernelRun.Run(() =>
        {
            first = Record.Exception(() => ManagedRaceDetectionKernels.LaunchLateRaceAfterBarriersKernel(a, 3, blockDimX: Threads));
            ManagedRaceDetectionKernels.LaunchOwnElementRoundsKernel(counts, 3, blockDimX: Threads);
            second = Record.Exception(() => ManagedRaceDetectionKernels.LaunchLateRaceAfterBarriersKernel(a, 3, blockDimX: Threads));
        });

        Assert.IsType<GpuDataRaceException>(first);
        Assert.Equal(Enumerable.Repeat(3, Threads), counts);
        Assert.IsType<GpuDataRaceException>(second);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void LateRaceAfterBarriersKernel_LaunchRunInTheWaitOfTheScheduler_OuterRaceIsStillReported()
    {
        Skip.IfNot(StateMachineFallbackListTests.IsManagedStackBuild(), "A wait of the scheduler exists only in the stack model.");
        var a = new int[Threads];
        var context = new ReentrantContext(() =>
            ManagedRaceDetectionKernels.LaunchOwnElementRoundsKernel(new int[Threads], 3, blockDimX: Threads));

        var race = Race(() => RunInContext(context, () =>
            ManagedRaceDetectionKernels.LaunchLateRaceAfterBarriersKernel(a, OuterRounds, blockDimX: Threads)));

        // The other launch ran and ended while this one was far from its race, and the race is reported all the same
        Assert.True(context.RanInner);
        Assert.False(string.IsNullOrEmpty(race.Message));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OwnElementRoundsKernel_RacingLaunchRunInTheWaitOfTheScheduler_OuterRunsToTheEnd()
    {
        Skip.IfNot(StateMachineFallbackListTests.IsManagedStackBuild(), "A wait of the scheduler exists only in the stack model.");
        var a = new int[Threads];
        Exception? inner = null;
        var context = new ReentrantContext(() => inner = Record.Exception(() =>
            ManagedRaceDetectionKernels.LaunchLateRaceAfterBarriersKernel(new int[Threads], 3, blockDimX: Threads)));

        ManagedKernelRun.Run(() => RunInContext(context, () =>
            ManagedRaceDetectionKernels.LaunchOwnElementRoundsKernel(a, OuterRounds, blockDimX: Threads)));

        Assert.True(context.RanInner);
        Assert.IsType<GpuDataRaceException>(inner);
        Assert.Equal(Enumerable.Repeat(OuterRounds, Threads), a);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void LateRaceAfterBarriersKernel_GridThatFailsToInitializeBeforeIt_DoesNotBlockTheNextLaunch()
    {
        var a = new int[Threads];
        Exception? failure = null;
        Exception? next = null;

        ManagedKernelRun.Run(() =>
        {
            // A negative block count fails inside the initialization of the grid, whatever the thread did before
            failure = Record.Exception(() => ManagedGpuContext.InitializeGrid(-1, 0u, false));
            next = Record.Exception(() => ManagedRaceDetectionKernels.LaunchLateRaceAfterBarriersKernel(a, 3, blockDimX: Threads));
        });

        Assert.NotNull(failure);
        Assert.IsType<GpuDataRaceException>(next);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void LateRaceAfterBarriersKernel_StateMachineLaunchRunInTheWaitOfTheScheduler_OuterRaceIsStillReported()
    {
        Skip.IfNot(StateMachineFallbackListTests.IsManagedStackBuild(), "A wait of the scheduler exists only in the stack model.");
        var a = new int[Threads];
        var own = new int[Threads];
        Exception? inner = null;
        var context = new ReentrantContext(() => inner = Record.Exception(() =>
            ManagedRaceDetectionKernels.LaunchOwnElementKernel(own, new int[Threads], blockDimX: Threads)));

        Race(() => RunInContext(context, () =>
            ManagedRaceDetectionKernels.LaunchLateRaceAfterBarriersKernel(a, OuterRounds, blockDimX: Threads)));

        // The kernel without a barrier runs as a state machine on the thread that waits; it neither fails on the detector
        // of the launch that waits nor empties its ranges
        Assert.True(context.RanInner);
        Assert.Null(inner);
        Assert.All(own, static v => Assert.Equal(1, v));
    }

    // The launch runs with <context> as the synchronization context of the thread, which is the one of the waits
    private static void RunInContext(SynchronizationContext context, Action launch)
    {
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            launch();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(null);
        }
    }


    // The launch ends without an exception; what the tally of its detector held
    private static ManagedRaceCapture Quiet(Action launch)
    {
        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(launch);
            return capture;
        }
        finally
        {
            // What the capture holds stays readable after it is released
            capture.Dispose();
        }
    }

    // The launch fails with the race of the detector, whichever way the kernel is run
    private static GpuDataRaceException Race(Action launch)
    {
        var ex = Record.Exception(() => ManagedKernelRun.Run(launch));
        return Assert.IsType<GpuDataRaceException>(ex);
    }

    // A reference to a struct is registered like a reference to a scalar: the threads that write its field race
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void RefStructKernel_EveryThreadWritesAFieldOfTheReference_ReportsTheRace()
    {
        var point = new RaceDetectionPoint();

        var race = Race(() => ManagedRaceDetectionKernels.LaunchRefStructKernel(ref point, blockDimX: Threads));

        Assert.Contains("of p (", race.Message, StringComparison.Ordinal);
    }

    // A ref readonly reference to a struct is registered like an in reference: the read of the field races with the write
    // of the ref argument that names the same variable
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void RefReadOnlyStructKernel_ThreadZeroWritesAndTheOthersReadTheSameVariable_ReportsTheRace()
    {
        var point = new RaceDetectionPoint();
        var output = new int[Threads];

        var race = Race(() =>
            ManagedRaceDetectionKernels.LaunchRefReadOnlyStructKernel(ref point, in point, output, blockDimX: Threads));

        Assert.Contains("of w (", race.Message, StringComparison.Ordinal);
    }
}
