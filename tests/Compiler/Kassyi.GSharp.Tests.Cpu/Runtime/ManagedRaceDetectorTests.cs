#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// The race detector of the managed path (<see cref="ManagedRaceProbe"/>): chosen accesses, <c>Gpu.SyncWarp</c> arrivals
/// and returns and epochs are fed to it in a chosen order. Threads 0 to 31 are the lanes of warp 0, threads 32 to 63 those
/// of warp 1. A shuffle, a vote and a reduction are not events of the detector: they order nothing, so a test that has one
/// feeds nothing between the accesses.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public class ManagedRaceDetectorTests
{
    private static GpuDataRaceException Race(Action access) => Assert.Throws<GpuDataRaceException>(access);

    private static void NoRace(Action access) => Assert.Null(Record.Exception(access));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_OneThreadWritesThenReadsAndWritesAgain_NoRace()
    {
        var rig = new RaceDetectorRig();

        NoRace(() =>
        {
            rig.Write(5, 0);
            rig.Read(5, 0);
            rig.Write(5, 0);
        });
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_NeighbourElementsOfOneEightByteChunk_NoRaceAndNoExtension()
    {
        var rig = new RaceDetectorRig();

        NoRace(() =>
        {
            rig.Write(0, 0);
            rig.Write(33, 1);
            rig.Read(33, 1);
            rig.Read(0, 0);
        });

        Assert.Equal(0, rig.Probe.ExtensionCount);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_ReadByAnotherWarpAfterABarrier_NoRace()
    {
        var rig = new RaceDetectorRig();
        rig.Write(0, 0);

        rig.Probe.Barrier();

        // Reads of the other warps after the barrier do not conflict with the write before it nor with each other
        NoRace(() => rig.Read(33, 0));
        NoRace(() => rig.Read(34, 0));
        NoRace(() => rig.Read(65, 0));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_ReadByTheOtherLaneAfterASyncWarpOfBoth_NoRace()
    {
        var rig = new RaceDetectorRig();
        rig.Write(0, 0);

        rig.Probe.SyncWarp(0, 0, 1);

        NoRace(() => rig.Read(1, 0));
        NoRace(() => rig.Write(1, 0));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_AdditionsOfThreeWarpsOfOneKind_NoRaceAndNoMark()
    {
        var rig = new RaceDetectorRig();

        NoRace(() =>
        {
            rig.Add(0, 0);
            rig.Add(33, 0);
            rig.Add(65, 0);
            rig.Add(1, 0);
        });

        Assert.False(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_ExchangesOfTheSameValueByTwoWarps_NoRaceAndNoMark()
    {
        var rig = new RaceDetectorRig();

        NoRace(() =>
        {
            rig.Atomic(0, 0, ManagedRaceAtomicFamily.Exchange, 7);
            rig.Atomic(33, 0, ManagedRaceAtomicFamily.Exchange, 7);
        });

        Assert.False(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_ReadsOfThreeWarpsAndRepeatedReads_NoRaceAndOneExtension()
    {
        var rig = new RaceDetectorRig();

        NoRace(() =>
        {
            rig.Read(0, 0);
            rig.Read(33, 0);
            for (var tid = 0; tid < 96; tid += 3)
            {
                rig.Read(tid, 0);
                rig.Read(tid, 0);
            }
        });

        // The witnesses of the reads of two warps live in one extension, which the later reads do not add to
        Assert.Equal(1, rig.Probe.ExtensionCount);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_RangeOfOneElement_IsCheckedAsOneElement()
    {
        // The range is registered by hand: whether the generated code registers a range for a ref argument is decided by
        // the emitter, not by the detector
        var rig = new RaceDetectorRig();
        var cell = GC.AllocateArray<int>(1, pinned: true);
        var address = Marshal.UnsafeAddrOfPinnedArrayElement(cell, 0);
        rig.Probe.RegisterArgument(new ManagedRaceRange(address, sizeof(int), sizeof(int), "r"));

        rig.Probe.Write(0, address, sizeof(int));

        var exception = Race(() => rig.Probe.Write(33, address, sizeof(int)));
        Assert.Contains("element 0 of r (4 bytes)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_AddressOutsideEveryRange_IsNotChecked()
    {
        var rig = new RaceDetectorRig();
        var unregistered = GC.AllocateArray<int>(4, pinned: true);
        var address = Marshal.UnsafeAddrOfPinnedArrayElement(unregistered, 0);

        NoRace(() =>
        {
            rig.Probe.Write(0, address, sizeof(int));
            rig.Probe.Write(33, address, sizeof(int));
        });

        // Memory that no range names is left alone and no page is taken for it. Which arguments get a range (an array of a
        // generic or of a non-unmanaged element type gets none) is decided by the emitter, not by the detector
        Assert.Equal(0, rig.Probe.PageCount);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detector_NullAndEmptyRanges_AreDropped()
    {
        var probe = new ManagedRaceProbe();
        probe.BeginLaunch(new ManagedRaceRange(0, 16, 4, "null"), new ManagedRaceRange(1024, 0, 4, "empty"));
        probe.BeginBlock();

        NoRace(() =>
        {
            probe.Write(0, 1024, 4);
            probe.Write(33, 1024, 4);
        });
        Assert.Equal(0, probe.PageCount);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_SyncWarpOfDisjointMasks_OrdersOnlyWithinEachMask()
    {
        var rig = new RaceDetectorRig();
        rig.Write(0, 0);
        rig.Write(2, 1);

        rig.Probe.SyncWarp(0, 0, 1);
        rig.Probe.SyncWarp(64, 2, 3);

        NoRace(() => rig.Read(1, 0));
        NoRace(() => rig.Read(3, 1));
        Race(() => rig.Read(1, 1));
        Race(() => rig.Read(3, 0));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_SyncWarpsThatChainThroughALane_OrderTheEndsOfTheChain()
    {
        var rig = new RaceDetectorRig();
        rig.Write(0, 0);

        rig.Probe.SyncWarp(0, 0, 1);
        rig.Probe.SyncWarp(64, 1, 2);

        NoRace(() => rig.Read(2, 0));
        Race(() => rig.Read(3, 0));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_ShuffleBetweenTheAccesses_DoesNotOrderThem()
    {
        var rig = new RaceDetectorRig();
        rig.Write(0, 0);

        // A shuffle is no event of the detector: the CUDA guide gives it no memory ordering
        Race(() => rig.Read(1, 0));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_ArrivalOfAnEarlierEpoch_IsNotJoined()
    {
        var rig = new RaceDetectorRig();
        rig.Probe.Arrive(0, 0);
        rig.Probe.Barrier();
        rig.Write(0, 0);
        rig.Probe.Arrive(1, 1);

        // Lane 0 never arrived in this epoch: its arrival of the epoch before must not order its write
        rig.Probe.Join(1, 0, 1);

        Race(() => rig.Read(1, 0));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_LaneSetOrderedBeforeALaterRead_BecomesTheSingleRead()
    {
        var rig = new RaceDetectorRig();
        rig.Read(0, 0);
        rig.Read(1, 0);
        rig.Probe.SyncWarp(0, 0, 1, 2);

        // Lane 2 is ordered after both readers, and its read takes their place
        rig.Read(2, 0);

        // Lane 3 is ordered after none: a write meets the read of lane 2 only
        var exception = Race(() => rig.Write(3, 0));
        Assert.Contains("read at <unknown site> by thread (2, 0, 0)", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("thread (0, 0, 0)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_ReadsOfTwoWarps_KeepAWitnessOfEachWarp()
    {
        var rig = new RaceDetectorRig();
        rig.Read(0, 0);
        rig.Read(33, 0);

        var fromThirdWarp = Race(() => rig.Write(64, 0));
        var fromFirstWarp = Race(() => rig.Write(1, 0));
        var fromSecondWarp = Race(() => rig.Write(34, 0));

        Assert.Contains("read at <unknown site> by thread (0, 0, 0)", fromThirdWarp.Message, StringComparison.Ordinal);
        Assert.Contains("thread (33, 0, 0)", fromFirstWarp.Message, StringComparison.Ordinal);
        Assert.Contains("thread (0, 0, 0)", fromSecondWarp.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_EightByteReadAcrossTwoElements_IsCheckedPerElement()
    {
        var rig = new RaceDetectorRig();
        rig.Write(0, 1);

        NoRace(() => rig.Probe.Read(33, rig.At(2), 8));
        var exception = Race(() => rig.Probe.Read(33, rig.At(0), 8));
        Assert.Contains("element 1 of a", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_BytesOfOneElementWrittenByTwoLanes_NoRace()
    {
        var rig = new RaceDetectorRig();

        NoRace(() =>
        {
            rig.WriteBytes(0, 0, 1);
            rig.WriteBytes(1, 1, 1);
        });

        Assert.Equal(1, rig.Probe.ExtensionCount);
        Race(() => rig.WriteBytes(2, 0, 2));
        Race(() => rig.Read(3, 0));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_EpochWrapsAtTwentyFourBits_ForgetsTheOldRecords()
    {
        var rig = new RaceDetectorRig(beginBlock: false);
        rig.Write(0, 0);

        // The record is of the epoch 1, and the epoch after the wrap has the same low 24 bits
        rig.Probe.ForceEpoch(0x00FFFFFF);
        rig.Probe.Barrier();

        Assert.Equal(0x01000001L, rig.Probe.Epoch);
        NoRace(() => rig.Read(33, 0));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_PageFromThePoolAfterARegistration_IsEmpty()
    {
        var probe = new ManagedRaceProbe();
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Marshal.UnsafeAddrOfPinnedArrayElement(memory, 0);
        probe.BeginLaunch();
        probe.BeginBlock();
        probe.RegisterHeapBlock(start, 64 * sizeof(int));
        probe.Write(0, start, sizeof(int));
        probe.UnregisterRange(start);

        // The page of the block that went away holds the write, and is taken again for the next block at the address
        probe.RegisterHeapBlock(start, 64 * sizeof(int));

        NoRace(() => probe.Write(33, start, sizeof(int)));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_OverlappingRanges_AreMergedIntoOne()
    {
        var probe = new ManagedRaceProbe();
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Marshal.UnsafeAddrOfPinnedArrayElement(memory, 0);

        // The first two overlap in the bytes 4 to 7; a search over them as separate ranges finds the second one for the
        // bytes 6 and 7 and the first one for the bytes 2 and 3
        probe.BeginLaunch(
            new ManagedRaceRange(start, 8, sizeof(int), "a"),
            new ManagedRaceRange(start + 4, 8, sizeof(int), "b"),
            new ManagedRaceRange(start + 20, 8, sizeof(int), "c"));
        probe.BeginBlock();

        probe.Write(0, start + 6, 2);

        Race(() => probe.Write(33, start + 2, 6));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_ElementOfAnInnerRange_IsNamedByTheInnermostRange()
    {
        var probe = new ManagedRaceProbe();
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Marshal.UnsafeAddrOfPinnedArrayElement(memory, 0);
        probe.BeginLaunch(
            new ManagedRaceRange(start, 64 * sizeof(int), sizeof(int), "a"),
            new ManagedRaceRange(start + 8, 16, sizeof(int), "s"));
        probe.BeginBlock();
        probe.Write(0, start + 40, 4);
        probe.Write(0, start + 12, 4);

        var outer = Race(() => probe.Write(33, start + 40, 4));
        var inner = Race(() => probe.Write(33, start + 12, 4));

        Assert.Contains("element 10 of a", outer.Message, StringComparison.Ordinal);
        Assert.Contains("element 1 of s", inner.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_SignedAndUnsignedMinimum_AreNotTheSameKind()
    {
        var signed = new RaceDetectorRig();
        signed.Atomic(0, 0, ManagedRaceAtomicFamily.Min);
        signed.Atomic(33, 0, ManagedRaceAtomicFamily.MinUnsigned);

        var unsigned = new RaceDetectorRig();
        unsigned.Atomic(0, 0, ManagedRaceAtomicFamily.MinUnsigned);
        unsigned.Atomic(33, 0, ManagedRaceAtomicFamily.MinUnsigned);

        Assert.True(signed.Probe.OrderDependent);
        Assert.False(unsigned.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_EpochOfBlocksAndBarriers_GrowsByOneForEach()
    {
        var rig = new RaceDetectorRig(beginBlock: false);
        var start = rig.Probe.Epoch;

        rig.Probe.BeginBlock();
        rig.Probe.Barrier();
        rig.Probe.Barrier();

        Assert.Equal(start + 3, rig.Probe.Epoch);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_RaceThatThrows_LeavesTheElementUsable()
    {
        var rig = new RaceDetectorRig();
        rig.Write(0, 0);
        Race(() => rig.Write(33, 0));

        // The failed write changed nothing and left no lock behind: the first writer still races, an ordered one does not
        Race(() => rig.Read(34, 0));
        rig.Probe.Barrier();
        NoRace(() => rig.Write(35, 0));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_RegionThatGrows_KeepsWhatWasRememberedOfItsElements()
    {
        var probe = new ManagedRaceProbe();
        var small = GC.AllocateArray<int>(16, pinned: true);
        var grown = GC.AllocateArray<int>(32, pinned: true);
        var smallStart = Marshal.UnsafeAddrOfPinnedArrayElement(small, 0);
        var grownStart = Marshal.UnsafeAddrOfPinnedArrayElement(grown, 0);
        probe.BeginLaunch();
        probe.BeginBlock();
        probe.RegisterSharedMemory(smallStart, 16 * sizeof(int), sizeof(int));
        probe.Write(0, smallStart, sizeof(int));

        probe.ReplaceRange(smallStart, grownStart, 32 * sizeof(int));

        var exception = Race(() => probe.Read(33, grownStart, sizeof(int)));
        Assert.Contains("byte 0 of shared memory region #1 (4 bytes)", exception.Message, StringComparison.Ordinal);
        NoRace(() => probe.Read(33, smallStart, sizeof(int)));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_ManyPagesTouched_ReturnsAtMostSixteenMegabytesToThePool()
    {
        var probe = new ManagedRaceProbe();
        var elements = 1500 * RacePageElements;
        var memory = GC.AllocateUninitializedArray<int>(elements, pinned: true);
        var start = Marshal.UnsafeAddrOfPinnedArrayElement(memory, 0);
        probe.BeginLaunch(new ManagedRaceRange(start, (nint)elements * sizeof(int), sizeof(int), "big"));
        probe.BeginBlock();
        for (var page = 0; page < 1500; page++)
        {
            probe.Write(0, start + (page * RacePageElements * sizeof(int)), sizeof(int));
        }

        Assert.Equal(1500, probe.PageCount);
        probe.EndLaunch();

        Assert.InRange(probe.PooledBytes, 1, 16L * 1024 * 1024);
    }

    private const int RacePageElements = 1024;

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 33)]
    [InlineData(0, 1)]
    [InlineData(33, 0)]
    public void Detector_TwoWritesThatNothingOrders_Race(int first, int second)
    {
        var rig = new RaceDetectorRig();
        rig.Write(first, 0);

        var exception = Race(() => rig.Write(second, 0));

        Assert.Contains("write at", exception.Message, StringComparison.Ordinal);
        Assert.Equal(Math.Min(first, second), ManagedRaceProbe.AttributedThreadOf(exception));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 33)]
    [InlineData(0, 1)]
    [InlineData(33, 0)]
    public void Detector_WriteAndReadThatNothingOrders_RaceInBothOrders(int first, int second)
    {
        var writeFirst = new RaceDetectorRig();
        writeFirst.Write(first, 0);
        var readFirst = new RaceDetectorRig();
        readFirst.Read(first, 0);

        Race(() => writeFirst.Read(second, 0));
        Race(() => readFirst.Write(second, 0));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_ReadAndAnUnorderedAtomicUpdate_Race()
    {
        var rig = new RaceDetectorRig();
        rig.Add(0, 0);

        var exception = Race(() => rig.Read(33, 0));

        Assert.Contains("atomic Add at", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Or make the other access atomic as well", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_WriteAndAnUnorderedAtomicRead_Race()
    {
        var rig = new RaceDetectorRig();
        rig.Probe.AtomicRead(0, rig.At(0), 4);

        var exception = Race(() => rig.Write(33, 0));

        Assert.Contains("atomic read at", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_AtomicUpdateAndAnUnorderedPlainWrite_Race()
    {
        var rig = new RaceDetectorRig();
        rig.Write(0, 0);

        Race(() => rig.Add(33, 0));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_AdditionsThatUseTheirResult_AreMarked()
    {
        var rig = new RaceDetectorRig();

        NoRace(() =>
        {
            rig.Add(0, 0, usesResult: true);
            rig.Add(33, 0, usesResult: true);
        });

        Assert.True(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_ExchangesOfDifferentValues_AreMarked()
    {
        var rig = new RaceDetectorRig();

        rig.Atomic(0, 0, ManagedRaceAtomicFamily.Exchange, 7);
        rig.Atomic(33, 0, ManagedRaceAtomicFamily.Exchange, 8);

        Assert.True(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_AndThenAdditionOfSyncedLanes_MarksTheNextUnorderedAddition()
    {
        var rig = new RaceDetectorRig();
        rig.Atomic(0, 0, ManagedRaceAtomicFamily.And, 3);
        rig.Probe.SyncWarp(0, 0, 1);
        rig.Atomic(1, 0, ManagedRaceAtomicFamily.Add);
        Assert.False(rig.Probe.OrderDependent);

        // The lane that follows the earlier ones through no sync meets a set of two kinds
        rig.Atomic(2, 0, ManagedRaceAtomicFamily.Add);

        Assert.True(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_AdditionThatUsedItsResultBeforeASync_MarksTheNextUnorderedAddition()
    {
        var rig = new RaceDetectorRig();
        rig.Add(0, 0, usesResult: true);
        rig.Probe.SyncWarp(0, 0, 1);
        rig.Add(1, 0);
        Assert.False(rig.Probe.OrderDependent);

        rig.Add(2, 0);

        Assert.True(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_ReadThatAnAdditionDoesNotClear_StillRacesWithAnUnorderedAddition()
    {
        var rig = new RaceDetectorRig();
        rig.Read(0, 0);
        rig.Probe.SyncWarp(0, 0, 1);

        // Ordered after the read, the addition does not remove it: lane 2 is ordered after nothing
        rig.Add(1, 0);

        Race(() => rig.Add(2, 0));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_AdditionsOfFourAndEightBytes_AreMarked()
    {
        var rig = new RaceDetectorRig();

        NoRace(() =>
        {
            rig.Add(0, 0, size: 4);
            rig.Add(33, 0, size: 8);
        });

        Assert.True(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_WriteToPartOfAnElementReadWhole_RacesWithTheLaneNotOrdered()
    {
        var rig = new RaceDetectorRig();
        rig.Read(0, 0);
        rig.Read(1, 0);
        rig.ReadBytes(2, 0, 1);
        rig.Probe.SyncWarp(0, 0, 3);

        // Lane 3 is ordered after lane 0 but not after lane 1; lane 2 read another byte and is not part of it
        var exception = Race(() => rig.WriteBytes(3, 1, 1));

        Assert.Contains("read at <unknown site> by thread (1, 0, 0)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_MessageOfTwoWrites_NamesEverythingInTheOrderOfTheThreads()
    {
        var expected = string.Join(
            "\n",
            "G#: data race on element 7 of a (4 bytes) in block (2, 3, 4):",
            "  write at Kernels.cs(12,9) in Kernels.Fill by thread (0, 0, 0) (warp 0, lane 0)",
            "  write at Kernels.cs(14,5) in Kernels.Fill by thread (1, 0, 1) (warp 1, lane 1)",
            "No barrier and no Gpu.SyncWarp orders these accesses, so the GPU leaves the result undefined.",
            "Put Gpu.SyncThreads() between them. If both threads update the location, use an atomic operation " +
            "(Interlocked or Gpu.Atomic*); if every thread writes the same value, use Interlocked.Exchange.");
        var rig = new RaceDetectorRig();
        rig.Probe.SetBlock(2, 3, 4);
        rig.Probe.BlockDimX = 8;
        rig.Probe.BlockDimY = 4;
        var low = rig.Site("Kernels.cs", 12, 9, "Kernels.Fill", ManagedRaceAccessKind.Write);
        var high = rig.Site("Kernels.cs", 14, 5, "Kernels.Fill", ManagedRaceAccessKind.Write);

        rig.Write(33, 7, high);
        var foundSecond = Race(() => rig.Write(0, 7, low));
        var other = new RaceDetectorRig();
        other.Probe.SetBlock(2, 3, 4);
        other.Probe.BlockDimX = 8;
        other.Probe.BlockDimY = 4;
        var otherLow = other.Site("Kernels.cs", 12, 9, "Kernels.Fill", ManagedRaceAccessKind.Write);
        var otherHigh = other.Site("Kernels.cs", 14, 5, "Kernels.Fill", ManagedRaceAccessKind.Write);
        other.Write(0, 7, otherLow);
        var foundFirst = Race(() => other.Write(33, 7, otherHigh));

        // The same text whichever of the two the detector meets second
        Assert.Equal(expected, foundSecond.Message);
        Assert.Equal(expected, foundFirst.Message);
        Assert.Equal(0, ManagedRaceProbe.AttributedThreadOf(foundSecond));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_MessageOfTwoLanesOfOneWarp_NamesSyncWarpAndTheShuffle()
    {
        var rig = new RaceDetectorRig();
        rig.Write(2, 0);

        var exception = Race(() => rig.Read(3, 0));

        Assert.Contains("Gpu.SyncWarp(mask) with both lanes in the mask between them, or Gpu.SyncThreads()",
            exception.Message, StringComparison.Ordinal);
        Assert.Contains("A shuffle, vote or reduction does not order memory.", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("If both threads update", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Or make the other access atomic", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_MessageOfSharedMemoryAndTheHeap_NamesTheMemoryByItsKind()
    {
        var probe = new ManagedRaceProbe();
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Marshal.UnsafeAddrOfPinnedArrayElement(memory, 0);
        probe.BeginLaunch();
        probe.BeginBlock();
        probe.RegisterSharedMemory(start, 32 * sizeof(int), sizeof(int));
        probe.RegisterHeapBlock(start + (32 * sizeof(int)), 32 * sizeof(int));
        probe.Write(0, start + 12, 4);
        probe.Write(0, start + (32 * sizeof(int)) + 8, 4);

        var shared = Race(() => probe.Write(33, start + 12, 4));
        var heap = Race(() => probe.Write(33, start + (32 * sizeof(int)) + 8, 4));

        Assert.Contains("data race on byte 12 of shared memory region #1 (4 bytes)", shared.Message, StringComparison.Ordinal);
        Assert.Contains("data race on byte 8 of a block of the device heap (4 bytes)", heap.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_WriteAndExitThenBarrierThenReadByAnotherThread_IsNotReportedYetAndUndecided()
    {
        // OPEN: whether the GPU makes the write of a thread that wrote and exited visible to the threads that pass the next
        // barrier is undecided (the documentation orders the memory of the threads that arrive at a barrier, and an exited
        // thread arrives at none). The detector does not report this form, as every other write before a barrier. If it is
        // decided that the write is not ordered, this test changes to expect a race and the detector gets an exit entry.
        var rig = new RaceDetectorRig();
        rig.Write(1, 0);

        rig.Probe.Barrier();

        NoRace(() => rig.Read(0, 0));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_ReadAgainAfterASyncWarp_StillRacesWithAWriteOfTheOtherLane()
    {
        var rig = new RaceDetectorRig();
        rig.Read(0, 5);

        // Lane 1 learns the first read; the second read of lane 0 comes after the call and is not known to it
        rig.Probe.SyncWarp(0, 0, 1);
        rig.Read(0, 5);

        Race(() => rig.Write(1, 5));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_UpdateOfAnotherKindAfterAnOrderedOne_MarksTheNextUnorderedUpdate()
    {
        var rig = new RaceDetectorRig();
        rig.Add(0, 3);

        // The And of lane 1 is ordered after the addition: nothing to mark yet, but the element now holds two kinds
        rig.Probe.SyncWarp(0, 0, 1);
        rig.Atomic(1, 3, ManagedRaceAtomicFamily.And, 0xFF);
        Assert.False(rig.Probe.OrderDependent);

        // An addition of lane 2 is not ordered against the And of lane 1, which does not commute with it
        rig.Add(2, 3);
        Assert.True(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_ExchangesOfDifferentWidthsOnTheSameElement_MarkTheLaunch()
    {
        var rig = new RaceDetectorRig();

        // The same operand, but eight bytes write the neighbour element too: the last writer decides what it holds
        rig.Probe.Atomic(0, rig.At(0), 8, ManagedRaceAtomicFamily.Exchange, 5);
        Assert.False(rig.Probe.OrderDependent);
        rig.Probe.Atomic(1, rig.At(0), 4, ManagedRaceAtomicFamily.Exchange, 5);

        Assert.True(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void BeginLaunch_WhileAnotherLaunchRuns_FailsAndKeepsTheRangesOfTheFirst()
    {
        var rig = new RaceDetectorRig();
        rig.Write(0, 3);

        Assert.Throws<InvalidOperationException>(() => rig.Probe.BeginLaunch(new ManagedRaceRange(rig.Base, 16, 4, "other")));

        // The ranges and the records of the first launch are as they were
        Race(() => rig.Read(33, 3));

        rig.Probe.EndLaunch();
        NoRace(() => rig.Probe.BeginLaunch(new ManagedRaceRange(rig.Base, 16, 4, "next")));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Detector_SetOfLanesAgainstAnotherWarp_NamesTheReaderThatNothingOrders()
    {
        var rig = new RaceDetectorRig();
        var first = rig.Site("Kernel.cs", 10, 5, "Kernel", ManagedRaceAccessKind.Read);
        var second = rig.Site("Kernel.cs", 11, 5, "Kernel", ManagedRaceAccessKind.Read);
        rig.Read(0, 0, first);
        rig.Read(1, 0, second);

        // Lanes 0 and 1 of warp 1 meet: lane 0 of warp 1 now knows lane 1 of warp 1, whose clock is the same number as
        // the clock of the reader in lane 1 of warp 0; that is another thread and orders nothing
        rig.Probe.SyncWarp(0, 32, 33);

        var exception = Race(() => rig.Write(32, 0));

        Assert.Contains("Kernel.cs(10,5)", exception.Message, StringComparison.Ordinal);
        Assert.Contains("by thread (0, 0, 0)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Detector_ManyWarpsReadOneElementWithoutLocking_ReportNoFalseRaceAndKeepTheRace()
    {
        var rig = new RaceDetectorRig();
        const int Rounds = 20000;

        // Two warps read the element, so it stays the record of "reads of several warps": each later whole read of it
        // takes the lock-free path and none of them changes the record
        rig.Read(0, 7);
        rig.Read(32, 7);

        var tasks = new List<Task>();
        for (var warp = 2; warp < 8; warp++)
        {
            var tid = warp * 32;
            tasks.Add(Task.Run(() =>
            {
                for (var i = 0; i < Rounds; i++)
                {
                    rig.Read(tid, 7);
                }
            }));
        }

        await Task.WhenAll(tasks);

        // Reads do not race with reads, and a write that nothing orders after all of them still does
        Race(() => rig.Write(256, 7));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Detector_LockedReadsWhileOtherLanesReadLockFree_ReportNoFalseRaceAndKeepTheRace()
    {
        var rig = new RaceDetectorRig();
        const int Rounds = 3000;

        rig.Read(0, 7);
        rig.Read(32, 7);

        var tasks = new List<Task>();
        for (var warp = 2; warp < 6; warp++)
        {
            var tid = warp * 32;
            tasks.Add(Task.Run(() =>
            {
                for (var i = 0; i < Rounds; i++)
                {
                    rig.Read(tid, 7);
                }
            }));
        }

        // A lane of warp 0 reads single bytes of the element: each of its reads takes the lock and rewrites the record
        tasks.Add(Task.Run(() =>
        {
            for (var i = 0; i < Rounds; i++)
            {
                rig.ReadBytes(1, (7 * 4) + (i % 4), 1);
            }
        }));

        await Task.WhenAll(tasks);

        Race(() => rig.Write(200, 7));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Detector_ThreadsOfManyWarpsAtOnce_ReportNoFalseRace()
    {
        var rig = new RaceDetectorRig();
        const int Warps = 8;
        const int Rounds = 2000;

        // Each warp reads a table nobody writes, adds to a counter and writes elements of its own
        var tasks = new List<Task>();
        for (var warp = 0; warp < Warps; warp++)
        {
            var tid = warp * 32;
            tasks.Add(Task.Run(() =>
            {
                for (var i = 0; i < Rounds; i++)
                {
                    rig.Read(tid, i % 64);
                    rig.Add(tid, 100);
                    rig.Write(tid, 200 + (tid / 32 * 16) + (i % 16));
                    rig.Read(tid, 200 + (tid / 32 * 16) + (i % 16));
                }
            }));
        }

        await Task.WhenAll(tasks);

        Assert.False(rig.Probe.OrderDependent);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Detector_ThreadsOfManyWarpsWriteOneElement_OnlyRacesAreReported()
    {
        var rig = new RaceDetectorRig();
        var reported = 0;
        var tasks = new List<Task>();
        for (var warp = 0; warp < 8; warp++)
        {
            var tid = warp * 32;
            tasks.Add(Task.Run(() =>
            {
                for (var i = 0; i < 500; i++)
                {
                    try
                    {
                        rig.Write(tid, 5);
                    }
                    catch (GpuDataRaceException)
                    {
                        Interlocked.Increment(ref reported);
                    }
                }
            }));
        }

        await Task.WhenAll(tasks);

        // The warp that wrote first keeps the element and never races with itself; every write of the other seven does
        Assert.Equal(7 * 500, reported);
    }

    // Two lanes of a warp read every element, then both pass a Gpu.SyncWarp, again and again: the lane set of an element
    // goes back into its record at the next read, and its extension is free for the next element that needs one
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_TwoLanesReadEveryElementAfterEachSyncWarp_ReusesTheExtensions()
    {
        var rig = new RaceDetectorRig();
        NoRace(() =>
        {
            for (var iteration = 0; iteration < 32; iteration++)
            {
                for (var element = 0; element < RaceDetectorRig.Elements; element++)
                {
                    rig.Read(0, element);
                    rig.Read(1, element);
                }

                rig.Probe.SyncWarp(0, 0, 1);
            }
        });

        Assert.InRange(rig.Probe.ExtensionCount, 1, RaceDetectorRig.Elements);
    }
}
