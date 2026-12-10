#nullable enable
using System;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Runtime.Interop;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

[Collection(TestCollections.DeviceExclusive)]
public class GpuBufferTests : TranspilerTestBase
{
    private const int WordsPerChunk = PinnedStagingBuffer.Size / sizeof(uint);

    // One element past 2 GiB of 4 KiB blocks: the byte count no longer fits int, the element count does
    private const int LargeBlockCount = (int)((1L << 31) / PageBlock.ByteSize) + 1;
    // The 2 GiB host copy and the 2 GiB buffer (device or fallback host memory), plus a margin
    private const long LargeRequiredFreeMemory = 5L << 30;
    // What the two copies add to the budgeted memory of the host: both buffers, plus the 8 MiB the CPU fallback test
    // grew beyond them when measured, with room to spare
    private const long LargeBudgetGrowth = 2 * (long)LargeBlockCount * PageBlock.ByteSize + (256L << 20);
    private static readonly TimeSpan CompletionTimeout = TimeSpan.FromSeconds(10);

    public GpuBufferTests()
    {
    }

    [SkippableTheory]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1024)]
    public void GpuBuffer_RoundTripData_PreservesContents(int count)
    {
        using var _ctxScope = new GpuKernelLoader.CudaContextScope();

        int[] sourceData = new int[count];
        for (int i = 0; i < count; i++)
        {
            sourceData[i] = i * 42;
        }

        using var buffer = new GpuBuffer<int>(count);
        Assert.Equal(count, buffer.Length);

        // When Length is 0, device pointer is technically unspecified but should not crash
        if (count > 0)
        {
            Assert.NotEqual(IntPtr.Zero, buffer.DevicePointer);
        }

        buffer.CopyToDevice(sourceData);

        int[] destData = new int[count];
        buffer.CopyToHost(destData);

        Assert.Equal(sourceData, destData);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    public async Task CopyToDevice_IsOrderedBeforeSubsequentNonBlockingStreamWork()
    {
        CudaCapability.EnsureGpuAvailable();

        const int count = 64 * 1024;
        var initial = new uint[count];
        var updated = new uint[count];
        var readBack = new uint[count];
        Array.Fill(initial, 0x11111111u);

        using var buffer = CudaTestEnvironment.InContext(static () => new GpuBuffer<uint>(count));
        var stream = CudaTestEnvironment.InContext(static () => new CudaStream());
        try
        {
            for (var iteration = 0; iteration < 32; iteration++)
            {
                var expected = 0xABCD0000u | (uint)iteration;
                Array.Fill(updated, expected);
                Array.Clear(readBack);

                buffer.CopyToDevice(initial);
                buffer.CopyToDevice(updated);

                await CudaHostTransfer.CopyToHostAsync(buffer.DevicePointer, readBack.AsMemory(), stream.Handle)
                    .AsTask().WaitAsync(CompletionTimeout);

                for (var i = 0; i < readBack.Length; i++)
                {
                    if (readBack[i] != expected)
                    {
                        Assert.Fail(
                            $"Iteration {iteration}, word {i} was 0x{readBack[i]:X8}, expected 0x{expected:X8}.");
                    }
                }
            }
        }
        finally
        {
            CudaTestEnvironment.InContext(stream.Dispose);
        }
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1)]
    [InlineData(WordsPerChunk - 1)]
    [InlineData(WordsPerChunk)]
    [InlineData(WordsPerChunk + 1)]
    [InlineData((2 * WordsPerChunk) + 7)]
    public async Task CopyToDevice_AcrossStagingChunkBoundaries_RoundTripsOnNonBlockingStream(int count)
    {
        CudaCapability.EnsureGpuAvailable();

        var source = new uint[count];
        for (var i = 0; i < source.Length; i++)
        {
            source[i] = Pattern(i);
        }

        using var buffer = CudaTestEnvironment.InContext(() => new GpuBuffer<uint>(count));
        var stream = CudaTestEnvironment.InContext(static () => new CudaStream());
        try
        {
            buffer.CopyToDevice(source);

            var destination = new uint[count];
            await CudaHostTransfer.CopyToHostAsync(buffer.DevicePointer, destination.AsMemory(), stream.Handle)
                .AsTask().WaitAsync(CompletionTimeout);

            for (var i = 0; i < destination.Length; i++)
            {
                if (destination[i] != source[i])
                {
                    Assert.Fail($"Word {i} was 0x{destination[i]:X8}, expected 0x{source[i]:X8}.");
                }
            }
        }
        finally
        {
            CudaTestEnvironment.InContext(stream.Dispose);
        }
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void CopyToDevice_SequentialUploads_ReuseStagingBuffers()
    {
        CudaCapability.EnsureGpuAvailable();

        var source = new uint[4096];
        for (var i = 0; i < source.Length; i++)
        {
            source[i] = Pattern(i);
        }

        using var buffer = CudaTestEnvironment.InContext(static () => new GpuBuffer<uint>(4096));
        buffer.CopyToDevice(source);
        var allocatedBefore = PinnedStagingPool.AllocatedCount;

        for (var i = 0; i < 64; i++)
        {
            buffer.CopyToDevice(source);
        }

        Assert.Equal(allocatedBefore, PinnedStagingPool.AllocatedCount);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    public void Constructor_OnThreadWithoutContext_AllocatesAndRestoresThread()
    {
        CudaCapability.EnsureGpuAvailable();

        // A new OS thread has no current CUDA context and no active CudaContextScope.
        Exception? failure = null;
        var currentBefore = new IntPtr(-1);
        var currentAfter = new IntPtr(-1);
        var readBack = new float[256];
        var thread = new Thread(() =>
        {
            try
            {
                CudaException.ThrowIfError(CudaDriverApi.cuCtxGetCurrent(out currentBefore));
                using var buffer = new GpuBuffer<float>(readBack.Length);
                CudaException.ThrowIfError(CudaDriverApi.cuCtxGetCurrent(out currentAfter));

                var source = new float[readBack.Length];
                for (var i = 0; i < source.Length; i++)
                {
                    source[i] = i * 0.5f;
                }

                buffer.CopyToDevice(source);
                buffer.CopyToHost(readBack);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.Start();
        thread.Join();

        Assert.Null(failure);
        Assert.Equal(IntPtr.Zero, currentBefore);
        Assert.Equal(IntPtr.Zero, currentAfter);
        for (var i = 0; i < readBack.Length; i++)
        {
            Assert.Equal(i * 0.5f, readBack[i]);
        }
    }

    [SkippableFact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void GpuBuffer_NegativeLength_ThrowsArgumentOutOfRangeException()
    {
        using var _ctxScope = new GpuKernelLoader.CudaContextScope();

        Assert.Throws<ArgumentOutOfRangeException>(() => new GpuBuffer<int>(-1));
    }

    [SkippableFact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void GpuBuffer_OversizedSpan_ThrowsArgumentException()
    {
        using var _ctxScope = new GpuKernelLoader.CudaContextScope();

        using var buffer = new GpuBuffer<int>(10);
        int[] oversizedData = new int[11];

        var ex1 = Assert.Throws<ArgumentException>(() => buffer.CopyToDevice(oversizedData));
        Assert.Contains("Source span is larger than the allocated device buffer", ex1.Message);

        var ex2 = Assert.Throws<ArgumentException>(() => buffer.CopyToHost(oversizedData));
        Assert.Contains("Destination span is larger than the allocated device buffer", ex2.Message);
    }

    [SkippableFact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void GpuBuffer_UseAfterDispose_ThrowsObjectDisposedException()
    {
        using var _ctxScope = new GpuKernelLoader.CudaContextScope();

        var buffer = new GpuBuffer<int>(10);
        buffer.Dispose();

        int[] data = new int[5];

        Assert.Throws<ObjectDisposedException>(() => buffer.CopyToDevice(data));
        Assert.Throws<ObjectDisposedException>(() => buffer.CopyToHost(data));

        // Double dispose should be safe and not throw
        var exception = Record.Exception(() => buffer.Dispose());
        Assert.Null(exception);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Category(TestCategory.Stress)]
    [Category(TestCategory.LargeMemory)]
    [Scenario(TestScenario.Boundary)]
    public void CopyToDeviceAndCopyToHost_BufferOf2GiBOrMore_RoundTrip()
    {
        CudaCapability.EnsureGpuAvailable();
        SkipUnlessLargeMemoryAvailable();
        SkipUnlessTheBudgetHoldsBothCopies();

        using var buffer = CudaTestEnvironment.InContext(static () => new GpuBuffer<PageBlock>(LargeBlockCount));
        AssertLargeRoundTrip(buffer);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Runtime)]
    [Category(TestCategory.Stress)]
    [Category(TestCategory.LargeMemory)]
    [Scenario(TestScenario.Boundary)]
    public void CopyToDeviceAndCopyToHost_BufferOf2GiBOrMoreInCpuFallbackMode_RoundTrip()
    {
        SkipUnlessLargeMemoryAvailable();
        SkipUnlessTheBudgetHoldsBothCopies();

        // ForceCpuFallback is AsyncLocal, so the override cannot leak into other tests.
        GpuKernelLoader.ForceCpuFallback = true;
        try
        {
            using var buffer = new GpuBuffer<PageBlock>(LargeBlockCount);
            AssertLargeRoundTrip(buffer);
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = false;
        }
    }

    private static void SkipUnlessLargeMemoryAvailable()
    {
        // The buffers are native, so the machine's free memory decides. GC.GetGCMemoryInfo() would not: under the heap
        // hard limit of the test hosts (tests/Directory.Build.props) its TotalAvailableMemoryBytes is that limit while
        // MemoryLoadBytes stays the load of the machine, which skipped this test on every run.
        var freeBytes = ProcessMemory.ReadAvailablePhysicalBytes();
        Skip.If(
            freeBytes < LargeRequiredFreeMemory,
            $"A copy of 2 GiB or more needs about 5 GiB of free memory; {freeBytes >> 20} MiB is free."
        );
    }

    private static void SkipUnlessTheBudgetHoldsBothCopies()
    {
        // Each test adds about two copies of over 2 GiB to what the host already holds: the host copy, and the "device"
        // buffer, which is native memory of this process in CPU fallback mode (the CUDA test grew the peak by 3.5 GB). The
        // large budget is sized for a host that runs the LargeMemory tests alone, as CI does; after every other test of
        // the assembly the host holds about 2.6 GB more and the budget breaks.
        if (MemoryBudget.Current is not { BudgetBytes: > 0 } watchdog)
        {
            return;
        }

        // The same collection as the watchdog's, so that garbage of earlier tests does not count as held memory
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        var neededBytes = ProcessMemory.ReadCurrentBytes() + LargeBudgetGrowth;
        if (neededBytes <= watchdog.BudgetBytes)
        {
            return;
        }

        var reason = $"Both copies would take this host to {neededBytes >> 20} MiB, over its {watchdog.Profile} memory "
            + $"budget of {watchdog.BudgetBytes >> 20} MiB: run the LargeMemory tests in a host of their own "
            + "(--filter \"Category=LargeMemory\").";

        // CI runs these tests in a step of their own: a skip there would leave the copies of 2 GiB or more untested
        // while the job stays green, so it fails instead
        if (IsContinuousIntegration())
        {
            Assert.Fail(reason);
        }

        Skip.If(true, reason);
    }

    private static bool IsContinuousIntegration() =>
        string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

    private static unsafe void AssertLargeRoundTrip(GpuBuffer<PageBlock> buffer)
    {
        var byteCount = (nuint)LargeBlockCount * PageBlock.ByteSize;
        var wordCount = checked((int)(byteCount / sizeof(uint)));
        var host = NativeMemory.Alloc(byteCount);
        try
        {
            var words = new Span<uint>(host, wordCount);
            for (var i = 0; i < words.Length; i++)
            {
                words[i] = Pattern(i);
            }

            var blocks = new Span<PageBlock>(host, LargeBlockCount);
            buffer.CopyToDevice(blocks);
            NativeMemory.Clear(host, byteCount);
            buffer.CopyToHost(blocks);

            for (var i = 0; i < words.Length; i++)
            {
                if (words[i] != Pattern(i))
                {
                    Assert.Fail($"Word {i} was 0x{words[i]:X8}, expected 0x{Pattern(i):X8}.");
                }
            }
        }
        finally
        {
            NativeMemory.Free(host);
        }
    }

    private static uint Pattern(int index) => unchecked(((uint)index * 2654435761u) + 17u);

    [InlineArray(ByteSize / sizeof(uint))]
    private struct PageBlock
    {
        public const int ByteSize = 4096;

        private uint _element0;
    }
}

