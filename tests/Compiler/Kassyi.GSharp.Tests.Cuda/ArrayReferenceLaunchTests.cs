using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Runtime.Interop;

namespace Kassyi.GSharp.Tests.Cuda;

/// <summary>
/// The CUDA launcher of a kernel that assigns a <c>ref</c> or <c>out</c> array parameter: a launch it rejects on a
/// stream that is being captured into a CUDA graph changes neither the graph nor the caller's variable, and it never
/// gives the caller the array of a launch that failed, also when another thread's synchronization took the launch's
/// error record.
/// </summary>
/// <remarks>
/// [WHY] Sequential: the record tests leave a record that a synchronization of any launch would consume.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class ArrayReferenceLaunchTests
{
    private const string CaptureRejected =
        "G#: kernel 'ArrayReferenceLaunchKernels.PickAfterGridSyncKernel' cannot be launched on a stream that is " +
        "being captured into a CUDA Graph: its ref/out parameter 'dst' is read back after the launch. End the " +
        "capture first.";

    // Two warps: the first fails, the second spends the delay
    private const int BlockSize = 64;
    private const int WarpSize = 32;

    // [WHY] The kernel waits at the grid barrier, so a launch on a capturing stream takes a capture epoch, whose abort
    // word a kernel node in front of the launch clears; the rejection must come before that node is captured, and
    // before the launcher clears the caller's out variable
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PickAfterGridSync_StreamBeingCaptured_LeavesTheGraphAndTheOutVariableAlone()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        int[] src = [1, 2, 3];
        int[] dst = [9];
        var original = dst;

        var (thrown, nodes) = CaptureAndCountNodes(stream, () =>
            ArrayReferenceLaunchKernels.LaunchPickAfterGridSyncKernel(src, out dst, blockDimX: 1,
                hStream: stream.Handle));

        var error = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(CaptureRejected, error.Message);
        Assert.Equal(0u, nodes);
        Assert.Same(original, dst);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PickAfterGridSyncPtr_StreamBeingCaptured_LeavesTheGraphAndTheProxyAlone()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        using var src = new GpuBuffer<int>(3);
        using var dst = new GpuBuffer<int>(1);
        var proxy = dst.ToProxy();
        var original = proxy;

        var (thrown, nodes) = CaptureAndCountNodes(stream, () =>
            ArrayReferenceLaunchKernels.LaunchPickAfterGridSyncKernelPtr(src.ToProxy(), ref proxy, blockDimX: 1,
                hStream: stream.Handle));

        var error = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(CaptureRejected, error.Message);
        Assert.Equal(0u, nodes);
        Assert.Equal(original.Data, proxy.Data);
        Assert.Equal(original.Length, proxy.Length);
    }

    // [WHY] While every record is owned, the launch records into the shared record, which a synchronization on another
    // thread consumes. The launcher must still see that its launch failed and throw, instead of giving the caller the
    // array that the failed launch assigned.
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task AssignThenFailPtr_SharedRecordConsumedElsewhere_ThrowsAndKeepsTheProxy()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        GSharpArrayProxy original = default;
        GSharpArrayProxy after = default;

        var (thrown, consumed) = await LaunchWhileAnotherThreadConsumesAsync(cycles =>
        {
            using var scope = new GpuKernelLoader.CudaContextScope();
            using var stream = new CudaStream();
            using var keys = new GpuBuffer<int>(BlockSize);
            using var src = new GpuBuffer<int>(4);
            using var dst = new GpuBuffer<int>(2);
            using var result = new GpuBuffer<int>(BlockSize);
            keys.CopyToDevice(FailingKeys());
            var proxy = dst.ToProxy();
            original = proxy;
            var error = Record.Exception(() => ArrayReferenceLaunchKernels.LaunchAssignThenFailKernelPtr(
                keys.ToProxy(), cycles, src.ToProxy(), ref proxy, result.ToProxy(), blockDimX: BlockSize,
                hStream: stream.Handle));
            after = proxy;
            return error;
        });

        AssertFailureTakenElsewhere(thrown, consumed);
        Assert.Equal(original.Data, after.Data);
        Assert.Equal(original.Length, after.Length);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public async Task AssignThenFail_SharedRecordConsumedElsewhere_ThrowsAndKeepsTheArray()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] src = [1, 2, 3, 4];
        int[] dst = [5, 6];
        var original = dst;
        var result = new int[BlockSize];

        var (thrown, consumed) = await LaunchWhileAnotherThreadConsumesAsync(cycles => Record.Exception(() =>
            ArrayReferenceLaunchKernels.LaunchAssignThenFailKernel(FailingKeys(), cycles, src, ref dst, result,
                blockDimX: BlockSize)));

        AssertFailureTakenElsewhere(thrown, consumed);
        Assert.Same(original, dst);
    }

    // The threads of the first warp fail, the others pass. [WHY] A whole warp: a failing thread in a warp whose other
    // threads spin may record its error only when they leave the loop, at the end of the launch
    private static int[] FailingKeys()
    {
        var keys = new int[BlockSize];
        Array.Fill(keys, ArrayReferenceLaunchKernels.FailKey, 0, WarpSize);
        return keys;
    }

    private static void AssertFailureTakenElsewhere(Exception? thrown, GSharpDeviceErrorSlot? consumed)
    {
        // The consumer took the launch's record: the case reached the window it is about
        Assert.True(consumed.HasValue,
            $"no other thread consumed the record of the launch; the launcher threw {thrown}");
        Assert.Equal(0u, consumed.Value.BlockX);
        Assert.Equal(0x80000000u, consumed.Value.Epoch & 0x80000000u);
        var error = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(LaunchErrorRecords.FailedLaunchRecordTakenMessage, error.Message);
    }

    // Runs launch on a thread whose launches find every record held, so that the launch records into the shared record,
    // while another thread consumes the first record any launch leaves. The threads that do not fail spend 100 ms, so
    // the consumer takes the record long before the launch ends and its launcher reads it.
    private static async Task<(Exception? Thrown, GSharpDeviceErrorSlot? Consumed)>
        LaunchWhileAnotherThreadConsumesAsync(Func<long, Exception?> launch)
    {
        long cycles = 100L * GpuClock.RateKilohertz();
        using var stop = new CancellationTokenSource();
        var consumer = ConsumeFirstRecordAsync(stop.Token);
        Exception? thrown;
        try
        {
            thrown = await Task.Run(() =>
            {
                using var held = LaunchErrorRecords.HoldEveryRecordForTest();
                return launch(cycles);
            }).WaitAsync(TimeSpan.FromSeconds(60));
        }
        finally
        {
            await stop.CancelAsync();
        }

        var consumed = await consumer.WaitAsync(TimeSpan.FromSeconds(10));
        return (thrown, consumed);
    }

    // Consumes the first device error record that any launch leaves, on another thread, until stop is requested
    private static Task<GSharpDeviceErrorSlot?> ConsumeFirstRecordAsync(CancellationToken stop) =>
        Task.Run<GSharpDeviceErrorSlot?>(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                if (DeviceErrorSlot.TryConsumeSlot(out var slot))
                {
                    return slot;
                }

                Thread.Sleep(1);
            }

            return null;
        });

    // Runs launch while the stream is being captured, and counts the nodes of the graph the capture made
    private static (Exception? Thrown, nuint Nodes) CaptureAndCountNodes(CudaStream stream, Action launch)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream.Handle, CUstreamCaptureMode.ThreadLocal));
        Exception? thrown;
        IntPtr graph;
        try
        {
            thrown = Record.Exception(launch);
        }
        finally
        {
            CudaException.ThrowIfError(CudaDriverApi.cuStreamEndCapture(stream.Handle, out graph));
        }

        try
        {
            nuint nodes = 0;
            CudaException.ThrowIfError(CudaDriverApi.cuGraphGetNodes(graph, IntPtr.Zero, ref nodes));
            return (thrown, nodes);
        }
        finally
        {
            CudaDriverApi.cuGraphDestroy(graph);
        }
    }
}
