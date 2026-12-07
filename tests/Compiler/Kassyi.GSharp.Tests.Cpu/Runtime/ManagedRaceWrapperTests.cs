#nullable enable
using System;
using System.Linq;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Runtime.Aot;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// The functions of <see cref="ManagedGpuContext"/> that the generated managed code calls to report an access
/// (<c>__gsharp_race_load</c> and its siblings): each reports the address and the size of the location it is given, once,
/// and hands the location or its value back, so that the generated code evaluates the location once.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.DeviceExclusive)]
public class ManagedRaceWrapperTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Load_Element_ReportsItsAddressAndReturnsTheValue()
    {
        int[] array = [1, 2, 7, 4];
        var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
        try
        {
            using var capture = ManagedRaceCapture.Begin();

            var value = ManagedGpuContext.__gsharp_race_load(in array[2], 5);

            Assert.Equal(7, value);
            var report = Assert.Single(capture.Reports);
            Assert.Equal(
                new ManagedRaceReport(ManagedRaceAccessKind.Read, handle.AddrOfPinnedObject() + (2 * sizeof(int)),
                    sizeof(int), default, 0, 0, false, 5),
                report);
        }
        finally
        {
            handle.Free();
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteReference_Element_ReportsAWriteAndLetsTheCallerAssign()
    {
        long[] array = [0, 0, 0];
        var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
        try
        {
            using var capture = ManagedRaceCapture.Begin();

            ManagedGpuContext.__gsharp_race_write_ref(ref array[1], 3) = 9L;

            Assert.Equal(9L, array[1]);
            var report = Assert.Single(capture.Reports);
            Assert.Equal(ManagedRaceAccessKind.Write, report.Kind);
            Assert.Equal(handle.AddrOfPinnedObject() + sizeof(long), report.Address);
            Assert.Equal((sizeof(long), 3), (report.Size, report.Site));
        }
        finally
        {
            handle.Free();
        }
    }

    // The location is evaluated once, and the read comes before the write
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UpdateReference_CompoundAssignment_ReportsReadThenWriteOfOneLocation()
    {
        int[] array = [10, 20];
        var calls = 0;
        int Index()
        {
            calls++;
            return 1;
        }

        using var capture = ManagedRaceCapture.Begin();

        ManagedGpuContext.__gsharp_race_update_ref(ref array[Index()], 8) += 5;

        Assert.Equal(25, array[1]);
        Assert.Equal(1, calls);
        Assert.Equal(
            [ManagedRaceAccessKind.Read, ManagedRaceAccessKind.Write],
            capture.Reports.Select(static r => r.Kind).ToArray());
        Assert.Equal(capture.Reports[0].Address, capture.Reports[1].Address);
    }

    // An out parameter that is not assigned yet cannot be passed by ref; the report keeps the value it has
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void WriteOutput_ParameterWithAValue_KeepsTheValueUntilTheCallerAssigns()
    {
        var holder = 5;
        using var capture = ManagedRaceCapture.Begin();

        ref var location = ref ManagedGpuContext.__gsharp_race_write_out(out holder, 2);
        var before = location;
        location = 6;

        Assert.Equal((5, 6), (before, holder));
        Assert.Equal(ManagedRaceAccessKind.Write, Assert.Single(capture.Reports).Kind);
    }

    // C# checks the element of a simple assignment after its value; the report follows the check, so that an access
    // that C# rejects is not reported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Store_IndexOutOfRange_ThrowsAndReportsNothing()
    {
        int[] array = [1, 2];
        using var capture = ManagedRaceCapture.Begin();

        Assert.Throws<IndexOutOfRangeException>(() => ManagedGpuContext.__gsharp_race_store(array, 2, 9, 1));
        Assert.Throws<IndexOutOfRangeException>(() => ManagedGpuContext.__gsharp_race_store(array, 2L, 9, 1));

        Assert.Empty(capture.Reports);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Store_ValidIndex_StoresReportsAndReturnsTheValue(bool wideIndex)
    {
        int[] array = [1, 2];
        using var capture = ManagedRaceCapture.Begin();

        var stored = wideIndex
            ? ManagedGpuContext.__gsharp_race_store(array, 1L, 9, 4)
            : ManagedGpuContext.__gsharp_race_store(array, 1, 9, 4);

        Assert.Equal((9, 9), (stored, array[1]));
        var report = Assert.Single(capture.Reports);
        Assert.Equal((ManagedRaceAccessKind.Write, 4), (report.Kind, report.Site));
    }

    // The value stored is the operand and the value compared with the second one, whichever order the C# call has:
    // Gpu.AtomicCAS (compared, stored) and Interlocked.CompareExchange (stored, compared) give the same report
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AtomicCompare_32BitPair_ReportsStoredAndComparedWhicheverOrderTheCallHas()
    {
        int[] cell = [0];
        using var capture = ManagedRaceCapture.Begin();

        Stage(cell, out var stage);
        ManagedGpuContext.__gsharp_race_atomic_compare<int>(stage, 5, 9, true, true, 1);
        ManagedGpuContext.__gsharp_race_atomic_compare<int>(stage, 9, 5, false, false, 2);

        var (first, second) = (capture.Reports[0], capture.Reports[1]);
        Assert.Equal((9UL, 5UL), (first.Operand, first.Operand2));
        Assert.Equal((first.Operand, first.Operand2), (second.Operand, second.Operand2));
        Assert.Equal(ManagedRaceAtomicFamily.CompareExchange, first.Family);
        Assert.Equal((true, false), (first.UsesResult, second.UsesResult));
        Assert.Equal(sizeof(int), first.Size);
    }

    // A 64-bit pair is reported exactly: both values travel in the entry, so no two different pairs look alike
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AtomicCompare_64BitPair_ReportsBothValuesExactly()
    {
        long[] cell = [0];
        using var capture = ManagedRaceCapture.Begin();

        Stage(cell, out var stage);
        ManagedGpuContext.__gsharp_race_atomic_compare<long>(stage, 0x1122334455667788L, long.MinValue + 3, true, true, 1);
        ManagedGpuContext.__gsharp_race_atomic_compare<long>(stage, 2L, 1L, true, true, 2);

        var reports = capture.Reports;
        Assert.Equal((unchecked((ulong)long.MinValue + 3UL), 0x1122334455667788UL), (reports[0].Operand, reports[0].Operand2));
        Assert.Equal((1UL, 2UL), (reports[1].Operand, reports[1].Operand2));
        Assert.All(reports, static r => Assert.Equal(sizeof(long), r.Size));
    }

    // A subtraction or a decrement reports the value it adds: the negation, as a bit pattern of the size of the location
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AtomicValue_NegatedOperand_ReportsTheTwosComplementOfTheLocationSize()
    {
        int[] cell = [0];
        long[] wide = [0];
        using var capture = ManagedRaceCapture.Begin();

        Stage(cell, out var stage);
        ManagedGpuContext.__gsharp_race_atomic_value<int>(stage, 5, (int)ManagedRaceAtomicFamily.Add, false, 1, negate: true);
        ManagedGpuContext.__gsharp_race_atomic_ref(ref cell[0], (int)ManagedRaceAtomicFamily.Add, 1UL, false, 2, negate: true);
        ManagedGpuContext.__gsharp_race_atomic_ref(ref wide[0], (int)ManagedRaceAtomicFamily.Add, 1UL, false, 3, negate: true);

        var reports = capture.Reports;
        Assert.Equal(0xFFFFFFFBUL, reports[0].Operand);
        Assert.Equal(0xFFFFFFFFUL, reports[1].Operand);
        Assert.Equal(ulong.MaxValue, reports[2].Operand);
    }

    // The operand is the bit pattern of the value in the size of its type, zero-extended
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AtomicValue_NegativeIntAndFloat_ReportsTheBitPatternZeroExtended()
    {
        int[] cell = [0];
        using var capture = ManagedRaceCapture.Begin();

        Stage(cell, out var stage);
        ManagedGpuContext.__gsharp_race_atomic_value<int>(stage, -1, (int)ManagedRaceAtomicFamily.Add, false, 1);
        ManagedGpuContext.__gsharp_race_atomic_value<float>(stage, 1f, (int)ManagedRaceAtomicFamily.FloatAdd, true, 2);

        Assert.Equal(0xFFFFFFFFUL, capture.Reports[0].Operand);
        Assert.Equal(0x3F800000UL, capture.Reports[1].Operand);
        Assert.Equal(ManagedRaceAtomicFamily.FloatAdd, capture.Reports[1].Family);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AtomicReference_NoOperand_ReportsTheFixedOperandAndHandsBackTheLocation()
    {
        int[] cell = [41];
        using var capture = ManagedRaceCapture.Begin();

        ref var location = ref ManagedGpuContext.__gsharp_race_atomic_ref(ref cell[0], (int)ManagedRaceAtomicFamily.Add, 1UL, true, 7);

        Assert.Equal(41, location);
        var report = Assert.Single(capture.Reports);
        Assert.Equal((ManagedRaceAtomicFamily.Add, 1UL, true, 7), (report.Family, report.Operand, report.UsesResult, report.Site));
    }

    // The tables of two methods get disjoint numbers, and a number resolves to the entry of its table
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RegisterSites_TwoTables_GetDisjointRangesThatResolve()
    {
        ManagedRaceSite[] first =
        [
            new("A.cs", 1, 2, "First", ManagedRaceAccessKind.Read),
            new("A.cs", 3, 4, "First", ManagedRaceAccessKind.Write)
        ];
        ManagedRaceSite[] second = [new("B.cs", 5, 6, "Second", ManagedRaceAccessKind.Atomic)];

        var firstNumber = ManagedGpuContext.__gsharp_race_register_sites(first);
        var secondNumber = ManagedGpuContext.__gsharp_race_register_sites(second);

        Assert.Equal(firstNumber + first.Length, secondNumber);
        Assert.True(ManagedRaceCapture.TryGetSite(firstNumber + 1, out var write));
        Assert.Equal(first[1], write);
        Assert.True(ManagedRaceCapture.TryGetSite(secondNumber, out var atomic));
        Assert.Equal(second[0], atomic);
        Assert.False(ManagedRaceCapture.TryGetSite(-1, out _));
    }

    // The table is a copy: changing the array after the registration does not change the registered site
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RegisterSites_ArrayChangedAfterwards_KeepsTheRegisteredSite()
    {
        ManagedRaceSite[] sites = [new("C.cs", 1, 1, "Copied", ManagedRaceAccessKind.Read)];

        var number = ManagedGpuContext.__gsharp_race_register_sites(sites);
        sites[0] = new("D.cs", 9, 9, "Changed", ManagedRaceAccessKind.Write);

        Assert.True(ManagedRaceCapture.TryGetSite(number, out var site));
        Assert.Equal("C.cs", site.File);
    }

    // An operand of more than 8 bytes cannot be kept in the bits of the report: it is refused, not written past them
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void AtomicValue_OperandOfMoreThanEightBytes_IsRefused()
    {
        var wide = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() => ManagedGpuContext.__gsharp_race_atomic_value(0, wide, 0, false, 0));
        Assert.Throws<ArgumentException>(
            () => ManagedGpuContext.__gsharp_race_atomic_compare(0, wide, wide, false, false, 0));
        Guid[] location = [wide];
        Assert.Throws<ArgumentException>(() =>
            ManagedGpuContext.__gsharp_race_atomic_at_compare(ref location[0], wide, wide, false, false, 0));
    }

    // Disposing a capture again after the next one has begun does not silence the next one
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_AgainAfterTheNextCaptureBegan_KeepsTheNextCaptureCollecting()
    {
        var first = ManagedRaceCapture.Begin();
        first.Dispose();
        using var second = ManagedRaceCapture.Begin();

        first.Dispose();
        int[] array = [1];
        var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
        try
        {
            _ = ManagedGpuContext.__gsharp_race_load(in array[0], 0);

            // The report of this array, whichever other report the process makes
            Assert.Single(second.Reports, report => report.Address == handle.AddrOfPinnedObject());
        }
        finally
        {
            handle.Free();
        }

        // A third capture is refused while the second is set; one that is returned all the same is disposed, so that it
        // cannot stay set for the tests that follow
        ManagedRaceCapture? stray = null;
        try
        {
            Assert.Throws<InvalidOperationException>(() => stray = ManagedRaceCapture.Begin());
        }
        finally
        {
            stray?.Dispose();
        }
    }

    // Without a capture the entries only run: nothing is collected and nothing fails
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Load_WithoutACapture_ReturnsTheValue()
    {
        int[] array = [3];

        Assert.Equal(3, ManagedGpuContext.__gsharp_race_load(in array[0], 0));
    }

    private static ref int Stage(int[] cell, out nint stage) =>
        ref ManagedGpuContext.__gsharp_race_atomic_stage(ref cell[0], out stage);

    private static ref long Stage(long[] cell, out nint stage) =>
        ref ManagedGpuContext.__gsharp_race_atomic_stage(ref cell[0], out stage);
}
