#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.DeviceLibrary;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// The managed path reports every access to memory that other GPU threads can see to the race entries: the kernels of
/// <see cref="ManagedRaceEntryKernels"/> run 32 threads whose accesses are counted by hand, in the state machine and
/// in the stack form alike (the stack build runs these tests as well).
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.DeviceExclusive)]
public class ManagedRaceEntryTests
{
    private const int Threads = 32;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AddElementsKernel_CompoundAssignment_ReadsTwiceAndWritesOnceEachThread()
    {
        var a = new int[Threads];
        var b = new int[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchAddElementsKernel(a, b, blockDimX: Threads));

        Assert.Equal(2 * Threads, capture.Count(ManagedRaceAccessKind.Read));
        Assert.Equal(Threads, capture.Count(ManagedRaceAccessKind.Write));
        Assert.Equal(0, capture.Count(ManagedRaceAccessKind.Atomic));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CopyThroughSpanKernel_SpanElement_WritesOnceAndReadsOnceEachThread()
    {
        var a = new int[Threads];
        var b = new int[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchCopyThroughSpanKernel(a, b, blockDimX: Threads));

        Assert.Equal((Threads, Threads), (capture.Count(ManagedRaceAccessKind.Read), capture.Count(ManagedRaceAccessKind.Write)));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ExchangeThroughSharedMemoryKernel_SharedMemoryAcrossABarrier_ReportsTheElements()
    {
        var output = new int[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchExchangeThroughSharedMemoryKernel(output, blockDimX: Threads));

        // One read of shared memory, one write of shared memory and one write of the output, per thread
        Assert.Equal((Threads, 2 * Threads), (capture.Count(ManagedRaceAccessKind.Read), capture.Count(ManagedRaceAccessKind.Write)));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FieldsOfElementsKernel_FieldOfAFieldOfAnElement_ReportsTheFieldsByAddress()
    {
        var p = new RaceEntryPair[Threads];
        var handle = GCHandle.Alloc(p, GCHandleType.Pinned);
        try
        {
            var capture = Run(() => ManagedRaceEntryKernels.LaunchFieldsOfElementsKernel(p, blockDimX: Threads));

            // p[i].X = i writes the field X; p[i].Y.Z += 1 reads and writes the field Z only, 4 bytes at its own address
            var start = handle.AddrOfPinnedObject();
            var element = Marshal.SizeOf<RaceEntryPair>();
            var fieldX = Enumerable.Range(0, Threads).Select(i => start + (i * element)).ToArray();
            var fieldZ = Enumerable.Range(0, Threads).Select(i => start + (i * element) + sizeof(int)).ToArray();
            Assert.Equal(fieldZ, Addresses(capture, ManagedRaceAccessKind.Read));
            Assert.Equal(fieldX.Concat(fieldZ).Order().ToArray(), Addresses(capture, ManagedRaceAccessKind.Write));
            Assert.All(capture.Reports, static report => Assert.Equal(sizeof(int), report.Size));
        }
        finally
        {
            handle.Free();
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RefLocalKernel_ReadAndWriteThroughTheReference_ReportsThemButNotTheInitializer()
    {
        var a = new int[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchRefLocalKernel(a, blockDimX: Threads));

        Assert.Equal((Threads, Threads), (capture.Count(ManagedRaceAccessKind.Read), capture.Count(ManagedRaceAccessKind.Write)));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RefConditionalKernel_AssignmentThroughTheConditional_ReportsTheElementOfTheBranchTaken()
    {
        var a = new int[Threads];
        var b = new int[Threads];
        var handleA = GCHandle.Alloc(a, GCHandleType.Pinned);
        var handleB = GCHandle.Alloc(b, GCHandleType.Pinned);
        try
        {
            var capture = Run(() => ManagedRaceEntryKernels.LaunchRefConditionalKernel(a, b, blockDimX: Threads));

            // Each thread writes its element, then reads and writes it: 2 writes and 1 read, in a for even threads and
            // in b for odd ones
            Assert.Equal((Threads, 2 * Threads), (capture.Count(ManagedRaceAccessKind.Read), capture.Count(ManagedRaceAccessKind.Write)));
            var expected = Enumerable.Range(0, Threads)
                .Select(i => (i % 2 == 0 ? handleA : handleB).AddrOfPinnedObject() + (i * sizeof(int))).Order().ToArray();
            Assert.Equal(expected, Addresses(capture, ManagedRaceAccessKind.Read));
            Assert.Equal(expected.Concat(expected).Order().ToArray(), Addresses(capture, ManagedRaceAccessKind.Write));
        }
        finally
        {
            handleA.Free();
            handleB.Free();
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CoalesceKernel_AssignmentOfNullElementsOnly_WritesOnlyWhereItAssigns()
    {
        // The even elements are null: the kernel assigns them, and only they are written
        var a = new int?[Threads];
        for (var i = 1; i < Threads; i += 2)
        {
            a[i] = 1;
        }

        var handle = GCHandle.Alloc(a, GCHandleType.Pinned);
        try
        {
            var capture = Run(() => ManagedRaceEntryKernels.LaunchCoalesceKernel(a, blockDimX: Threads));

            var element = Unsafe.SizeOf<int?>();
            var start = handle.AddrOfPinnedObject();
            Assert.Equal(
                Enumerable.Range(0, Threads).Select(i => start + (i * element)).ToArray(),
                Addresses(capture, ManagedRaceAccessKind.Read));
            Assert.Equal(
                Enumerable.Range(0, Threads / 2).Select(i => start + (2 * i * element)).ToArray(),
                Addresses(capture, ManagedRaceAccessKind.Write));
            Assert.All(a, static value => Assert.True(value.HasValue));
        }
        finally
        {
            handle.Free();
        }
    }

    // The detector may not check what the reports of an accessor receiver say: a field the accessor does not touch is not
    // part of the access
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PropertyKernel_ReceiverOfAnAccessor_IsMarkedAsNotChecked()
    {
        var b = new RaceEntryBox[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchPropertyKernel(b, blockDimX: Threads));

        var sites = capture.Reports.Select(static report => report.Site).Distinct().ToArray();
        Assert.NotEmpty(sites);
        foreach (var site in sites)
        {
            Assert.True(ManagedRaceCapture.TryGetSite(site, out var place));
            Assert.Equal(ManagedRaceSiteCheck.AccessorReceiver, place.Check);
            Assert.False(ManagedRaceCapture.IsSiteChecked(site));
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AddElementsKernel_PlainElements_AreChecked()
    {
        var a = new int[Threads];
        var b = new int[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchAddElementsKernel(a, b, blockDimX: Threads));

        Assert.NotEmpty(capture.Reports);
        foreach (var site in capture.Reports.Select(static report => report.Site).Distinct())
        {
            Assert.True(ManagedRaceCapture.TryGetSite(site, out var place));
            Assert.Equal(ManagedRaceSiteCheck.Checked, place.Check);
            Assert.True(ManagedRaceCapture.IsSiteChecked(site));
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PropertyKernel_AccessorsOfAnElement_ReportTheElementAsAWhole()
    {
        var b = new RaceEntryBox[Threads];
        var handle = GCHandle.Alloc(b, GCHandleType.Pinned);
        try
        {
            var capture = Run(() => ManagedRaceEntryKernels.LaunchPropertyKernel(b, blockDimX: Threads));

            var start = handle.AddrOfPinnedObject();
            var element = Unsafe.SizeOf<RaceEntryBox>();
            var elements = Enumerable.Range(0, Threads).Select(i => start + (i * element)).ToArray();
            Assert.Equal(elements, Addresses(capture, ManagedRaceAccessKind.Read));
            Assert.Equal(elements.Concat(elements).Order().ToArray(), Addresses(capture, ManagedRaceAccessKind.Write));
            Assert.All(capture.Reports, report => Assert.Equal(element, report.Size));
        }
        finally
        {
            handle.Free();
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ReadOnlyCopyKernel_NonReadonlyMethodOnAReadOnlySpanElement_ReportsTheCopyOfTheElement()
    {
        var b = new RaceEntryBox[Threads];
        var o = new int[Threads];
        var handle = GCHandle.Alloc(b, GCHandleType.Pinned);
        try
        {
            var capture = Run(() => ManagedRaceEntryKernels.LaunchReadOnlyCopyKernel(b, o, blockDimX: Threads));

            var start = handle.AddrOfPinnedObject();
            var element = Unsafe.SizeOf<RaceEntryBox>();
            var elements = Enumerable.Range(0, Threads).Select(i => start + (i * element)).ToHashSet();
            // The whole element is read once per thread, where the copy is made; the callee's read of its field is of
            // the copy, at another address
            var copies = capture.Reports.Where(report => report.Kind == ManagedRaceAccessKind.Read && elements.Contains(report.Address)).ToArray();
            Assert.Equal(Threads, copies.Length);
            Assert.All(copies, report => Assert.Equal(element, report.Size));
        }
        finally
        {
            handle.Free();
        }
    }

    // AddPair of the library assembly expands an operator macro whose target AddValues writes through its ref
    // parameters: the library's copies of both report, and the consumer's managed body calls them
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AddPairKernel_LibraryFunctionThatOnlyAccessesMemory_ReportsFromTheLibraryCopy()
    {
        Pair[] pairs = [new() { A = 1, B = 2 }, new() { A = 10, B = 20 }, new() { A = -5, B = 5 }, new() { A = 7, B = 0 }];
        var result = new int[4];
        var calls = new int[4];

        var capture = Run(() => CrossAssemblyKernels.LaunchAddPairKernel(pairs, result, calls, blockDimX: 4));

        // Per thread, the consumer reads pairs[tid] and writes result[tid] and calls[tid]; AddValues of the library writes
        // result.V and counter.Calls and reads counter.Calls: 2 reads and 4 writes
        Assert.Equal((2 * 4, 4 * 4), (capture.Count(ManagedRaceAccessKind.Read), capture.Count(ManagedRaceAccessKind.Write)));
        Assert.Equal([1, 1, 1, 1], calls);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RefParameterKernel_CalleeUsesTheParameter_ReportsInTheCallee()
    {
        var a = new int[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchRefParameterKernel(a, blockDimX: Threads));

        Assert.Equal((Threads, Threads), (capture.Count(ManagedRaceAccessKind.Read), capture.Count(ManagedRaceAccessKind.Write)));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DeviceFunctionReadKernel_ReadInAFunctionWithoutBarrier_IsReported()
    {
        var a = new int[Threads];
        var o = new int[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchDeviceFunctionReadKernel(a, o, blockDimX: Threads));

        Assert.Equal((Threads, Threads), (capture.Count(ManagedRaceAccessKind.Read), capture.Count(ManagedRaceAccessKind.Write)));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void NestedIndexKernel_ElementAsIndex_ReadsBothElements()
    {
        var a = new int[Threads];
        var b = new int[Threads];
        var o = new int[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchNestedIndexKernel(a, b, o, blockDimX: Threads));

        Assert.Equal((2 * Threads, Threads), (capture.Count(ManagedRaceAccessKind.Read), capture.Count(ManagedRaceAccessKind.Write)));
    }

    // Gpu.AtomicAdd (the result unused), Interlocked.CompareExchange (used) and Interlocked.Add of its result, per thread
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AtomicsKernel_AtomicOperations_AreReportedWithTheirFamilyAndOperand()
    {
        var c = new int[4];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchAtomicsKernel(c, blockDimX: Threads));

        Assert.Equal(3 * Threads, capture.Count(ManagedRaceAccessKind.Atomic));
        Assert.Equal(0, capture.Count(ManagedRaceAccessKind.Read) + capture.Count(ManagedRaceAccessKind.Write));
        var atomics = capture.Reports.Where(static report => report.Kind == ManagedRaceAccessKind.Atomic).ToArray();
        Assert.Equal(2 * Threads, atomics.Count(static r => r is { Family: ManagedRaceAtomicFamily.Add, UsesResult: false }));
        Assert.Equal(Threads, atomics.Count(static r => r is { Family: ManagedRaceAtomicFamily.CompareExchange, UsesResult: true }));
        Assert.All(atomics, static report => Assert.Equal(sizeof(int), report.Size));

        // The compare-and-swap of (expected 0, new 1) packs the pair exactly
        Assert.All(
            atomics.Where(static r => r.Family == ManagedRaceAtomicFamily.CompareExchange),
            static report => Assert.Equal(1UL, report.Operand));

        // The atomic add of 1 reports the operand 1; the add of the compare-and-swap's old value, 0 once and 1 after
        var addOperands = atomics.Where(static r => r.Family == ManagedRaceAtomicFamily.Add).Select(static r => r.Operand).ToArray();
        Assert.Equal(Threads + (Threads - 1), addOperands.Count(static operand => operand == 1UL));
        Assert.Equal(1, addOperands.Count(static operand => operand == 0UL));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void NegatedAndWideAtomicsKernel_SubtractAddAndWideCompare_ReportTheirExactOperands()
    {
        var c = new int[2];
        var w = new long[1];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchNegatedAndWideAtomicsKernel(c, w, blockDimX: Threads));

        var atomics = capture.Reports;
        Assert.Equal(3 * Threads, atomics.Length);
        // AtomicSub(5) adds -5 and Interlocked.Add(-1) adds -1, as the bit pattern of the size of the location
        Assert.Equal(Threads, atomics.Count(static r => r.Size == sizeof(int) && r.Operand == 0xFFFFFFFBUL));
        Assert.Equal(Threads, atomics.Count(static r => r.Size == sizeof(int) && r.Operand == 0xFFFFFFFFUL));
        // The 64-bit compare-and-swap reports the value it stores and the value it compares with, exactly
        Assert.Equal(
            Threads,
            atomics.Count(static r => r is { Family: ManagedRaceAtomicFamily.CompareExchange, Size: sizeof(long) } &&
                                      r.Operand == 0x1122334455667788UL && r.Operand2 == unchecked((ulong)long.MinValue + 3)));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ReorderedAtomicsKernel_NamedArgumentsInAnotherOrder_ReportTheValuesStoredAndCompared()
    {
        var c = new int[4];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchReorderedAtomicsKernel(c, blockDimX: 1));

        // The location is told by its parameter wherever it is written, and each report has the value stored (operand) and
        // the value compared with (operand2) whichever of them is written first
        Assert.Equal(4, capture.Reports.Length);
        Assert.Contains(capture.Reports, static r => r is { Family: ManagedRaceAtomicFamily.Add, Operand: 5, Operand2: 0 });
        Assert.Contains(capture.Reports, static r => r is { Family: ManagedRaceAtomicFamily.CompareExchange, Operand: 9, Operand2: 1 });
        Assert.Contains(capture.Reports, static r => r is { Family: ManagedRaceAtomicFamily.CompareExchange, Operand: 8, Operand2: 2 });
        Assert.Contains(capture.Reports, static r => r is { Family: ManagedRaceAtomicFamily.CompareExchange, Operand: 7, Operand2: 3 });
        Assert.All(capture.Reports, static r => Assert.Equal(sizeof(int), r.Size));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PropertyCoalesceKernel_SetterOfANullTag_WritesOnlyWhereItAssigns()
    {
        var b = new RaceEntryBox[Threads];
        for (var i = 1; i < Threads; i += 2)
        {
            b[i].Tag = 1;
        }

        var handle = GCHandle.Alloc(b, GCHandleType.Pinned);
        try
        {
            var capture = Run(() => ManagedRaceEntryKernels.LaunchPropertyCoalesceKernel(b, blockDimX: Threads));

            var element = Unsafe.SizeOf<RaceEntryBox>();
            var start = handle.AddrOfPinnedObject();
            Assert.Equal(Threads, capture.Count(ManagedRaceAccessKind.Read));
            Assert.Equal(
                Enumerable.Range(0, Threads / 2).Select(i => start + (2 * i * element)).ToArray(),
                Addresses(capture, ManagedRaceAccessKind.Write));
            Assert.All(capture.Reports, report => Assert.Equal(element, report.Size));
        }
        finally
        {
            handle.Free();
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MutatingGetterKernel_GetterThatIncrementsAField_ReadsAndWritesTheElement()
    {
        var b = new RaceEntryBox[Threads];
        var o = new int[Threads];
        var handle = GCHandle.Alloc(b, GCHandleType.Pinned);
        try
        {
            var capture = Run(() => ManagedRaceEntryKernels.LaunchMutatingGetterKernel(b, o, blockDimX: Threads));

            var element = Unsafe.SizeOf<RaceEntryBox>();
            var start = handle.AddrOfPinnedObject();
            var elements = Enumerable.Range(0, Threads).Select(i => start + (i * element)).ToArray();
            Assert.Equal(elements, Addresses(capture, ManagedRaceAccessKind.Read));
            Assert.Equal(2 * Threads, capture.Count(ManagedRaceAccessKind.Write));
            Assert.Equal(Enumerable.Repeat(1, Threads), b.Select(static e => e.Hits));
        }
        finally
        {
            handle.Free();
        }
    }

    // The site of each report names the access in the source of the kernel
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AddElementsKernel_Sites_NameTheAccessesOfTheKernelInSourceOrder()
    {
        var a = new int[Threads];
        var b = new int[Threads];

        var capture = Run(() => ManagedRaceEntryKernels.LaunchAddElementsKernel(a, b, blockDimX: Threads));

        var sites = capture.Reports.Select(static report => report.Site).Distinct().OrderBy(static site => site).ToArray();
        Assert.Equal(2, sites.Length);
        Assert.Equal(sites[0] + 1, sites[1]);
        Assert.True(ManagedRaceCapture.TryGetSite(sites[0], out var update));
        Assert.True(ManagedRaceCapture.TryGetSite(sites[1], out var read));
        Assert.Equal("ManagedRaceEntryKernels.cu.cs", update.File);
        Assert.Equal(update.File, read.File);
        Assert.Equal("AddElementsKernel", update.Member);
        Assert.Equal(ManagedRaceAccessKind.ReadWrite, update.Kind);
        Assert.Equal(ManagedRaceAccessKind.Read, read.Kind);
        Assert.Equal(update.Line, read.Line);
        Assert.True(update.Column < read.Column);
    }

    private static nint[] Addresses(ManagedRaceCapture capture, ManagedRaceAccessKind kind) =>
        capture.Reports.Where(report => report.Kind == kind).Select(static report => report.Address).Order().ToArray();

    private static ManagedRaceCapture Run(Action launch)
    {
        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(launch);
            return capture;
        }
        finally
        {
            // The reports stay readable after the capture is released
            capture.Dispose();
        }
    }
}
