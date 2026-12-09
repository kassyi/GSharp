#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// The ranges of the race detector (<see cref="ManagedRaceProbe"/>): an access that spans several of them, and what
/// the shadow keeps of the elements when a range is registered, grows or goes. Threads 0 to 31 are the lanes of warp 0,
/// threads 32 to 63 those of warp 1.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public class ManagedRaceDetectorRangeTests
{
    private const int Int = sizeof(int);

    private static nint Pin(int[] array) => Marshal.UnsafeAddrOfPinnedArrayElement(array, 0);

    private static GpuDataRaceException Race(Action access) => Assert.Throws<GpuDataRaceException>(access);

    private static void NoRace(Action access) => Assert.Null(Record.Exception(access));

    private static ManagedRaceProbe Start(params ManagedRaceRange[] ranges)
    {
        var probe = new ManagedRaceProbe();
        probe.BeginLaunch(ranges);
        probe.BeginBlock();
        return probe;
    }

    // A range replacement that fails half way (a record names an extension that is gone) leaves the old table the owner of
    // its pages: the end of the launch gives each page back once. Before the pages went back after the new table was
    // published, the page of the first replaced range went back twice
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void RegisterSharedMemory_ReplacementFailsHalfWay_ThePagesGoBackOnceAtTheEndOfTheLaunch()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start(new ManagedRaceRange(start, 16 * Int, Int, "first"),
            new ManagedRaceRange(start + (32 * Int), 16 * Int, Int, "second"));
        probe.Write(0, start, Int);
        // Two threads write different halves of one element of the second range: its record needs an extension
        probe.Write(0, start + (32 * Int), 2);
        probe.Write(1, start + (32 * Int) + 2, 2);
        Assert.True(probe.ExtensionCount > 0, "the record of the second range holds no extension");
        probe.DropExtensions();

        // The new region overlaps both, so both are replaced; the first carries its records, the second cannot
        Assert.ThrowsAny<Exception>(() => probe.RegisterSharedMemory(start + (8 * Int), 32 * Int, Int, "joined"));
        probe.EndLaunch();

        Assert.Equal(2 * PageBytes(), probe.PooledBytes);
    }

    // The bytes that one page of the shadow takes in the pool of a detector: one element of one range, then the end
    private static long PageBytes()
    {
        var memory = GC.AllocateArray<int>(4, pinned: true);
        var probe = Start(new ManagedRaceRange(Pin(memory), 4 * Int, Int, "one"));
        probe.Write(0, Pin(memory), Int);
        probe.EndLaunch();
        return probe.PooledBytes;
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Access_SpanningTwoNeighbourRanges_IsCheckedAgainstTheSecondToo()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start(new ManagedRaceRange(start, 32 * Int, Int, "first"),
            new ManagedRaceRange(start + (32 * Int), 32 * Int, Int, "second"));

        probe.Write(33, start + (32 * Int), Int);

        // Eight bytes from the last element of the first range: four of them are the first element of the second
        var exception = Race(() => probe.Read(0, start + (31 * Int), 2 * Int));
        Assert.Contains("element 0 of second", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Access_StartingBeforeARangeAndEndingInIt_IsChecked()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start(new ManagedRaceRange(start + (32 * Int), 32 * Int, Int, "second"));

        probe.Write(33, start + (32 * Int), Int);

        var exception = Race(() => probe.Read(0, start + (31 * Int), 2 * Int));
        Assert.Contains("element 0 of second", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Access_StartingInTheGapBetweenTwoRanges_IsCheckedInTheSecond()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start(new ManagedRaceRange(start, 16 * Int, Int, "first"),
            new ManagedRaceRange(start + (32 * Int), 16 * Int, Int, "second"));

        probe.Write(33, start + (33 * Int), Int);

        // Four elements from the gap: the last three are elements 0 to 2 of the second range
        var exception = Race(() => probe.Read(0, start + (31 * Int), 4 * Int));
        Assert.Contains("element 1 of second", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Access_InsideOneRange_TouchesOnlyItsElements()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start(new ManagedRaceRange(start, 32 * Int, Int, "first"),
            new ManagedRaceRange(start + (32 * Int), 32 * Int, Int, "second"));

        probe.Write(33, start + (32 * Int), Int);

        // The last element of the first range and nothing past it
        NoRace(() => probe.Read(0, start + (31 * Int), Int));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ReplaceRange_RegionInsideAnArray_KeepsTheRecordsOfTheArrayAndMovesThoseOfTheRegion()
    {
        var memory = GC.AllocateArray<int>(256, pinned: true);
        var moved = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var copy = Pin(moved);
        var probe = Start(new ManagedRaceRange(start, 256 * Int, Int, "a"));

        // A region inside the array is merged with it: the region starts at element 100 of the merged range
        probe.RegisterSharedMemory(start + (100 * Int), 16 * Int, Int);
        probe.Write(0, start, Int);
        probe.Write(0, start + (101 * Int), Int);

        probe.ReplaceRange(start + (100 * Int), copy, 32 * Int);

        // The array is a range of its own again and kept its record; the region took element 1 along and nothing else
        Race(() => probe.Read(33, start, Int));
        Race(() => probe.Read(33, copy + Int, Int));
        NoRace(() => probe.Read(33, copy, Int));

        // The bytes that the array still holds where the region was keep the record as well
        Race(() => probe.Read(33, start + (101 * Int), Int));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ReplaceRange_CopyMergedWithAnotherRange_KeepsTheRecordsOfBoth()
    {
        var shared = GC.AllocateArray<int>(16, pinned: true);
        var other = GC.AllocateArray<int>(64, pinned: true);
        var sharedStart = Pin(shared);
        var otherStart = Pin(other);
        var probe = Start(new ManagedRaceRange(otherStart, 64 * Int, Int, "b"));
        probe.RegisterSharedMemory(sharedStart, 16 * Int, Int);
        probe.Write(0, sharedStart + (3 * Int), Int);
        probe.Write(0, otherStart, Int);

        // The copy lies inside the array and is merged with it
        probe.ReplaceRange(sharedStart, otherStart + (8 * Int), 16 * Int);

        Race(() => probe.Read(33, otherStart + (11 * Int), Int));
        Race(() => probe.Read(33, otherStart, Int));
        NoRace(() => probe.Read(33, otherStart + (8 * Int), Int));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Message_TwoNamedRegionsOfSharedMemory_NameTheRegionOfTheRace()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start();
        probe.RegisterSharedMemory(start, 16 * Int, Int, "tileA");
        probe.RegisterSharedMemory(start + (16 * Int), 16 * Int, Int, "tileB");
        probe.Write(0, start + (3 * Int), Int);
        probe.Write(0, start + (19 * Int), Int);

        var first = Race(() => probe.Write(33, start + (3 * Int), Int));
        var second = Race(() => probe.Write(33, start + (19 * Int), Int));

        Assert.Contains("byte 12 of shared memory region tileA (4 bytes)", first.Message, StringComparison.Ordinal);
        Assert.Contains("byte 12 of shared memory region tileB (4 bytes)", second.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Message_NamedRegionMergedIntoAnArray_CountsBytesFromTheStartOfTheRegion()
    {
        var memory = GC.AllocateArray<int>(256, pinned: true);
        var start = Pin(memory);
        var probe = Start(new ManagedRaceRange(start, 256 * Int, Int, "a"));
        probe.RegisterSharedMemory(start + (100 * Int), 16 * Int, Int, "tile");
        probe.Write(0, start + (102 * Int), Int);

        var exception = Race(() => probe.Write(33, start + (102 * Int), Int));

        Assert.Contains("byte 8 of shared memory region tile (4 bytes)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RegisterRange_OverlappingARangeWithRecords_KeepsTheRecords()
    {
        var memory = GC.AllocateArray<int>(256, pinned: true);
        var start = Pin(memory);
        var probe = Start(new ManagedRaceRange(start, 128 * Int, Int, "a"));
        probe.Write(0, start + (10 * Int), Int);

        // A region that starts inside the array and goes past its end: the merged range is longer, the elements stay
        probe.RegisterSharedMemory(start + (64 * Int), 128 * Int, Int);

        Race(() => probe.Read(33, start + (10 * Int), Int));
    }

    // An int array of 1024 bytes (granule 4) and a region of 128 bytes of granule 2 that starts in its last four elements: the merged range has
    // granule gcd(4, 2) = 2, so every element of the array becomes two
    private static (ManagedRaceProbe Probe, nint Start) StartWithAnArrayThenAFinerRegion(Action<ManagedRaceProbe, nint> before)
    {
        var memory = GC.AllocateArray<int>(512, pinned: true);
        var start = Pin(memory);
        var probe = Start(new ManagedRaceRange(start, 256 * Int, Int, "a"));
        before(probe, start);
        probe.RegisterSharedMemory(start + (252 * Int), 128, 2, "bytes");
        return (probe, start);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RegisterRange_FinerGranuleMergedIn_SplitsTheRecordOfAnElementIntoItsHalves()
    {
        var (probe, start) = StartWithAnArrayThenAFinerRegion((p, s) => p.Write(0, s + (10 * Int), Int));

        // Both halves of a[10] were written; the neighbours were not
        Race(() => probe.Read(33, start + (10 * Int), Int));
        Race(() => probe.Read(33, start + (10 * Int), 2));
        Race(() => probe.Read(33, start + (10 * Int) + 2, 2));
        NoRace(() => probe.Read(33, start + (9 * Int), Int));
        NoRace(() => probe.Read(33, start + (11 * Int), Int));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RegisterRange_FinerGranuleMergedIn_KeepsTheBytesOfAPartialWriteApart()
    {
        // One byte of a[10] was written: the half that holds it keeps the record, the other half does not
        var (probe, start) = StartWithAnArrayThenAFinerRegion((p, s) => p.Write(0, s + (10 * Int) + 1, 1));

        Race(() => probe.Read(33, start + (10 * Int), 2));
        NoRace(() => probe.Read(33, start + (10 * Int) + 2, 2));
        NoRace(() => probe.Read(33, start + (10 * Int), 1));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RegisterRange_FinerGranuleMergedIn_SplitsTheReadersOfTwoWarps()
    {
        var (probe, start) = StartWithAnArrayThenAFinerRegion((p, s) =>
        {
            p.Read(0, s + (10 * Int), Int);
            p.Read(32, s + (10 * Int), Int);
        });

        // Two warps read all four bytes: a write of the second half still races with them, one of the first half too
        Race(() => probe.Write(64, start + (10 * Int) + 2, 2));
        Race(() => probe.Write(64, start + (10 * Int), 2));
        NoRace(() => probe.Write(64, start + (11 * Int), 2));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RegisterRange_CoarserGranuleAfterARemoval_DropsTheRecordsWithoutAFalseReport()
    {
        var memory = GC.AllocateArray<int>(512, pinned: true);
        var start = Pin(memory);
        var probe = Start(new ManagedRaceRange(start, 256 * Int, Int, "a"));
        probe.RegisterSharedMemory(start + (252 * Int), 128, 2, "bytes");
        probe.Write(0, start + (10 * Int), Int);

        // The finer region goes: the range has granule 4 again; the records of halves cannot be joined, so they are dropped
        probe.UnregisterRange(start + (252 * Int));

        NoRace(() => probe.Read(33, start + (10 * Int), Int));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ReplaceRange_RegionInsideAnArrayWithReadersOfTwoWarps_KeepsThemAtBothPlaces()
    {
        var memory = GC.AllocateArray<int>(256, pinned: true);
        var moved = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var copy = Pin(moved);
        var probe = Start(new ManagedRaceRange(start, 256 * Int, Int, "a"));
        probe.RegisterSharedMemory(start + (100 * Int), 16 * Int, Int, "tile");
        probe.Read(0, start + (101 * Int), Int);
        probe.Read(32, start + (101 * Int), Int);

        probe.ReplaceRange(start + (100 * Int), copy, 32 * Int);

        // The record of two warps went with the region and stayed with the array: a write races at both places
        Race(() => probe.Write(64, copy + Int, Int));
        Race(() => probe.Write(64, start + (101 * Int), Int));
        NoRace(() => probe.Write(64, copy, Int));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ReplaceRange_RegionInsideAnArrayWithAPartialWrite_KeepsTheBytesAtBothPlaces()
    {
        var memory = GC.AllocateArray<int>(256, pinned: true);
        var moved = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var copy = Pin(moved);
        var probe = Start(new ManagedRaceRange(start, 256 * Int, Int, "a"));
        probe.RegisterSharedMemory(start + (100 * Int), 16 * Int, Int, "tile");
        probe.Write(0, start + (101 * Int) + 1, 1);

        probe.ReplaceRange(start + (100 * Int), copy, 32 * Int);

        Race(() => probe.Read(33, copy + Int + 1, 1));
        Race(() => probe.Read(33, start + (101 * Int) + 1, 1));
        NoRace(() => probe.Read(33, copy + Int + 2, 1));
        NoRace(() => probe.Read(33, start + (101 * Int) + 2, 1));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RegisterRange_SameAddressAfterTheFirstRangeWasReleased_ReportsNoRaceOfTheOldBlock()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start();

        // A block of the device heap is freed and the next allocation gets the same address, in the same epoch
        probe.RegisterHeapBlock(start, 64 * Int);
        probe.Write(0, start, Int);
        probe.UnregisterRange(start);
        probe.RegisterHeapBlock(start, 64 * Int);

        NoRace(() => probe.Write(32, start, Int));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Message_TwoRegionsWithoutNames_TellTheRegionsApart()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start();
        probe.RegisterSharedMemory(start, 16 * Int, Int);
        probe.RegisterSharedMemory(start + (16 * Int), 16 * Int, Int);
        probe.Write(0, start + (3 * Int), Int);
        probe.Write(0, start + (19 * Int), Int);

        var first = Race(() => probe.Write(33, start + (3 * Int), Int));
        var second = Race(() => probe.Write(33, start + (19 * Int), Int));

        Assert.Contains("byte 12 of shared memory region #1 (4 bytes)", first.Message, StringComparison.Ordinal);
        Assert.Contains("byte 12 of shared memory region #2 (4 bytes)", second.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Message_RegionsOfTheNextBlock_AreNumberedFromOneAgain()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start();
        probe.RegisterSharedMemory(start, 16 * Int, Int);
        probe.UnregisterRange(start);
        probe.BeginBlock();
        probe.RegisterSharedMemory(start, 16 * Int, Int);
        probe.Write(0, start + (3 * Int), Int);

        var exception = Race(() => probe.Write(33, start + (3 * Int), Int));

        Assert.Contains("byte 12 of shared memory region #1 (4 bytes)", exception.Message, StringComparison.Ordinal);
    }

    // One registration or removal of a range builds again only the ranges it touches. The lookups of the table are checked
    // against the list of the parts that are registered: an address is held when a part covers it, and the part that a
    // report names is the innermost one (the one with the greatest start). The steps are in no order of address: neighbours
    // that touch, neighbours that overlap, one that bridges two ranges, two parts at one start, and the removal of the first,
    // a middle and the last range
    private enum Step
    {
        Add,
        Remove
    }

    private static readonly (Step Step, int Start, int Length, string Name)[] s_orderedSteps =
    [
        (Step.Add, 40, 8, "R1"),
        (Step.Add, 10, 10, "R2"),
        (Step.Add, 20, 10, "R3"),
        (Step.Add, 60, 4, "R6"),
        (Step.Add, 0, 5, "R5"),
        (Step.Add, 25, 20, "R4"),
        (Step.Add, 12, 2, "R7"),
        (Step.Add, 12, 4, "R9"),
        (Step.Remove, 12, 0, ""),
        (Step.Remove, 10, 0, ""),
        (Step.Remove, 25, 0, ""),
        (Step.Remove, 0, 0, ""),
        (Step.Remove, 60, 0, ""),
        (Step.Add, 5, 5, "R8"),
        (Step.Remove, 20, 0, ""),
        (Step.Remove, 12, 0, ""),
        (Step.Remove, 40, 0, ""),
        (Step.Remove, 5, 0, ""),
        (Step.Remove, 33, 0, "")
    ];

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RegisterAndUnregisterRange_StepsInNoOrderOfAddress_LookUpLikeTheListOfParts()
    {
        const int Elements = 72;
        var memory = GC.AllocateArray<int>(Elements, pinned: true);
        var start = Pin(memory);
        var probe = Start();
        var live = new List<(int Start, int End, string Name)>();

        foreach (var (step, from, length, name) in s_orderedSteps)
        {
            if (step == Step.Add)
            {
                probe.RegisterArgument(new ManagedRaceRange(start + (from * Int), length * Int, Int, name));
                live.Add((from, from + length, name));
            }
            else
            {
                probe.UnregisterRange(start + (from * Int));

                // The part registered first among those that start there goes, and a start that holds no part changes nothing
                var index = live.FindIndex(part => part.Start == from);
                if (index >= 0)
                {
                    live.RemoveAt(index);
                }
            }

            AssertLooksUpLike(probe, start, Elements, live);
        }

        Assert.Empty(live);
    }

    // Many ranges, registered from the highest address down and removed in a stride: the table stays sorted and exact
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RegisterAndUnregisterRange_ManyBlocksInDescendingOrder_LookUpLikeTheListOfParts()
    {
        const int Blocks = 120;
        const int Stride = 4;
        var memory = GC.AllocateArray<int>(Blocks * Stride, pinned: true);
        var start = Pin(memory);
        var probe = Start();
        var live = new List<(int Start, int End, string Name)>();

        for (var block = Blocks - 1; block >= 0; block--)
        {
            // Every third block is as long as its stride, so it touches the next one, and the others leave a gap
            var length = block % 3 == 0 ? Stride : Stride - 1;
            probe.RegisterArgument(new ManagedRaceRange(start + (block * Stride * Int), length * Int, Int, "B" + block));
            live.Add((block * Stride, (block * Stride) + length, "B" + block));
        }

        AssertLooksUpLike(probe, start, Blocks * Stride, live);

        for (var block = 0; block < Blocks; block += 5)
        {
            probe.UnregisterRange(start + (block * Stride * Int));
            live.RemoveAll(part => part.Start == block * Stride);
        }

        AssertLooksUpLike(probe, start, Blocks * Stride, live);
    }

    // A write by thread 33 and a read by thread 0 of each element in a new epoch: a race is reported where a part covers the
    // element, and it names the covering part with the greatest start
    private static void AssertLooksUpLike(ManagedRaceProbe probe, nint start, int elements,
        List<(int Start, int End, string Name)> live)
    {
        for (var element = 0; element < elements; element++)
        {
            probe.BeginBlock();
            probe.Write(33, start + (element * Int), Int);
            var exception = Record.Exception(() => probe.Read(0, start + (element * Int), Int));

            var innermost = default((int Start, int End, string Name));
            var held = false;
            foreach (var part in live)
            {
                if (part.Start <= element && element < part.End && (!held || part.Start > innermost.Start))
                {
                    innermost = part;
                    held = true;
                }
            }

            if (held)
            {
                var race = Assert.IsType<GpuDataRaceException>(exception);
                Assert.Contains(" of " + innermost.Name + " ", race.Message + " ", StringComparison.Ordinal);
            }
            else
            {
                Assert.Null(exception);
            }
        }
    }

    // The message names the first byte that both accesses touched, not the first byte of the four-byte element
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Message_TwoThreadsWriteTheSameByteOfAHeapBlock_NamesThatByte()
    {
        var memory = GC.AllocateArray<int>(64, pinned: true);
        var start = Pin(memory);
        var probe = Start();
        probe.RegisterHeapBlock(start, 64 * Int);
        probe.Write(0, start + 2, 1);

        var exception = Race(() => probe.Write(33, start + 2, 1));

        Assert.Contains("byte 2 of a block of the device heap (4 bytes)", exception.Message, StringComparison.Ordinal);
    }

    // The ranges are only address arithmetic for the detector, so addresses that no memory backs stand for arguments of
    // two gigabytes and more
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void BeginLaunch_ArgumentOfNearlyTwoGigabytes_RegistersTheRange()
    {
        const long start = 0x1000000000L;
        const long length = 2_147_483_000L;
        var probe = new ManagedRaceProbe();

        probe.BeginLaunch(new ManagedRaceRange((nint)start, (nint)length, 1, "big"));
        probe.BeginBlock();
        probe.Write(0, (nint)(start + length - 1), 1);

        var exception = Race(() => probe.Write(33, (nint)(start + length - 1), 1));
        Assert.Contains("element 2147482999 of big (1 bytes)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Access_OverlappingArgumentsThatMergeToMoreThanIntMaxValueElements_IsCheckedAtItsElement()
    {
        const long start = 0x1000000000L;
        var probe = Start(
            new ManagedRaceRange((nint)start, (nint)1_500_000_000L, 1, "a"),
            new ManagedRaceRange((nint)(start + 1_450_000_000L), (nint)1_500_000_000L, 1, "b"),
            new ManagedRaceRange((nint)(start + 2_900_000_000L), (nint)1_500_000_000L, 1, "c"));

        probe.Write(0, (nint)(start + 200_000_000L), 1);
        probe.Write(0, (nint)(start + 4_000_000_000L), 1);

        var first = Race(() => probe.Write(33, (nint)(start + 200_000_000L), 1));
        var second = Race(() => probe.Write(33, (nint)(start + 4_000_000_000L), 1));

        Assert.Contains("element 200000000 of a (1 bytes)", first.Message, StringComparison.Ordinal);
        Assert.Contains("element 1100000000 of c (1 bytes)", second.Message, StringComparison.Ordinal);
    }
}
