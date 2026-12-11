using System.Runtime.CompilerServices;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Runtime.Interop;
using Kassyi.GSharp.Tests.Shared.Differential;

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

    // Two warps: the threads of the first fail, the others pass
    private const int BlockSize = 64;
    private const int WarpSize = 32;

    private const string AssignThenFailName = "ArrayReferenceLaunchKernels.AssignThenFailKernel";

    // The source location of the switch expression of AssignThenFailKernel, which its error names
    private const string AssignThenFailSwitchSite = "AssignThenFailKernel at ArrayReferenceLaunchKernels.cu.cs(33,21)";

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

    // [WHY] The launcher of a kernel that returns a value allocates one result element per thread; on a capturing
    // stream it rejects the launch before that allocation, so a grid whose thread count does not fit the result array
    // still gets the capture rejection
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PickAndCount_StreamBeingCapturedWithAGridTooLargeForTheResult_RejectsTheCapture()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        int[] src = [1, 2, 3];
        int[] dst = [9];
        var original = dst;

        // 4194304 * 1024 = 2^32 threads: the dimensions pass the launch check, the result length does not fit a uint
        var (thrown, nodes) = CaptureAndCountNodes(stream, () =>
            ArrayReferenceLaunchKernels.LaunchPickAndCountKernel(src, out dst, gridDimX: 4194304, blockDimX: 1024,
                hStream: stream.Handle));

        var error = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Contains("'ArrayReferenceLaunchKernels.PickAndCountKernel'", error.Message);
        Assert.Contains("captured into a CUDA Graph", error.Message);
        Assert.Equal(0u, nodes);
        Assert.Same(original, dst);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void PickAndCount_HealthyLaunch_ReturnsOneValuePerThreadAndHandsBackTheArray()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] src = [1, 2, 3];
        int[] dst = [9];

        var counts = ArrayReferenceLaunchKernels.LaunchPickAndCountKernel(src, out dst, gridDimX: 2, blockDimX: 32);

        Assert.Equal(Enumerable.Repeat(1, 64), counts);
        Assert.Same(src, dst);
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

    // [WHY] While every record is owned, the launch records into the shared record, which the synchronization of any
    // launch consumes. The launcher must still see that its launch failed and throw, instead of giving the caller the
    // array reference that the failed launch assigned.
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void AssignThenFailPtr_SharedRecordConsumedElsewhere_ThrowsAndKeepsTheProxy()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        using var keys = new GpuBuffer<int>(BlockSize);
        using var src = new GpuBuffer<int>(4);
        using var dst = new GpuBuffer<int>(2);
        using var result = new GpuBuffer<int>(BlockSize);
        keys.CopyToDevice(FailingKeys());
        var proxy = dst.ToProxy();
        var original = proxy;

        var (thrown, consumed, epoch) = LaunchWhileRecordIsTaken(() =>
            ArrayReferenceLaunchKernels.LaunchAssignThenFailKernelPtr(keys.ToProxy(), src.ToProxy(), ref proxy,
                result.ToProxy(), blockDimX: BlockSize, hStream: stream.Handle));

        AssertFailureTakenElsewhere(thrown, consumed, epoch);
        Assert.Equal(original.Data, proxy.Data);
        Assert.Equal(original.Length, proxy.Length);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void AssignThenFail_SharedRecordConsumedElsewhere_ThrowsAndKeepsTheArray()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] src = [1, 2, 3, 4];
        int[] dst = [5, 6];
        var original = dst;

        var (thrown, consumed, epoch) = LaunchWhileRecordIsTaken(() =>
            ArrayReferenceLaunchKernels.LaunchAssignThenFailKernel(FailingKeys(), src, ref dst, new int[BlockSize],
                blockDimX: BlockSize));

        AssertFailureTakenElsewhere(thrown, consumed, epoch);
        Assert.Same(original, dst);
    }

    // [WHY] A launch whose record another synchronization took is thrown before the assignments (the launcher cannot
    // know what failed), and the restore of an out variable that the launcher cleared gives it back its value: the
    // two rules together leave the caller's variable as it was
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void AssignOutThenFail_SharedRecordConsumedElsewhere_ThrowsAndKeepsThePriorValue()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] src = [1, 2, 3, 4];
        int[] dst = [5, 6];
        var original = dst;

        var (thrown, consumed, epoch) = LaunchWhileRecordIsTaken(() =>
            ArrayReferenceLaunchKernels.LaunchAssignOutThenFailKernel(FailingKeys(), src, out dst,
                new int[BlockSize], blockDimX: BlockSize));

        Assert.True(consumed.HasValue, $"nothing consumed the record of the launch; the launcher threw {thrown}");
        Assert.Equal(consumed.Value.Epoch, epoch);
        var error = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(
            LaunchErrorRecords.FailedLaunchRecordTakenMessage("ArrayReferenceLaunchKernels.AssignOutThenFailKernel"),
            error.Message);
        Assert.Same(original, dst);
    }

    // [WHY] The launcher finds the launch's abort word at the epoch modulo the number of words, which it takes from the
    // size of the module's global as the device does: the epoch 0x80000000 | 0x7FFFF805 gives index 2053 of 4096, but
    // 5 for a count of 2048 and 14341 for 16384, where the launch wrote nothing
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignThenFail_SharedRecordConsumedElsewhereAtAHighWordIndex_ThrowsAndKeepsTheArray()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] src = [1, 2, 3, 4];
        int[] dst = [5, 6];
        var original = dst;

        (Exception? Thrown, GSharpDeviceErrorSlot? Consumed, uint Epoch) taken;
        using (LaunchErrorRecords.SharedEpochsAfterForTest(0x7FFFF804u))
        {
            taken = LaunchWhileRecordIsTaken(() =>
                ArrayReferenceLaunchKernels.LaunchAssignThenFailKernel(FailingKeys(), src, ref dst,
                    new int[BlockSize], blockDimX: BlockSize));
        }

        Assert.Equal(0xFFFFF805u, taken.Epoch);
        AssertFailureTakenElsewhere(taken.Thrown, taken.Consumed, taken.Epoch);
        Assert.Same(original, dst);
    }

    // [WHY] A launch of the shared range clears its abort word before it runs: a word that an earlier failed launch of
    // the same epoch left (the counter wraps around after 2^31 epochs, and live graphs share the words) must not make
    // a healthy launch throw
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignThenFail_WordLeftByFailedLaunchOfTheSameEpoch_HealthyLaunchHandsBackTheArray()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        using var held = LaunchErrorRecords.HoldEveryRecordForTest();
        var epochs = new List<uint>();
        using var read = LaunchErrorRecords.BeforeSharedRecordReadForTest(epochs.Add);
        int[] dst = [5, 6];
        int[] assigned = [1, 2, 3, 4];
        // The counter passes 2^31 - 1, as when it wraps around: both launches take the epoch 0x80000000
        using (LaunchErrorRecords.SharedEpochsAfterForTest(int.MaxValue))
        {
            Assert.Throws<SwitchExpressionException>(() => ArrayReferenceLaunchKernels.LaunchAssignThenFailKernel(
                FailingKeys(), assigned, ref dst, new int[BlockSize], blockDimX: BlockSize));
        }

        // [WHY] The kernel's own error (its record was read by the launcher) leaves the caller's variable with what the
        // kernel assigned before it failed, as C# does through the alias
        Assert.Same(assigned, dst);
        int[] src = [7, 8, 9];
        using (LaunchErrorRecords.SharedEpochsAfterForTest(int.MaxValue))
        {
            ArrayReferenceLaunchKernels.LaunchAssignThenFailKernel(new int[BlockSize], src, ref dst,
                new int[BlockSize], blockDimX: BlockSize);
        }

        Assert.Equal([0x80000000u, 0x80000000u], epochs);
        Assert.Same(src, dst);
    }

    // [WHY] The launcher reads the abort word of its own launch, so it throws only the record of its own epoch: the
    // error that another launch of the shared range left stays for that launch's synchronization
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignThenFail_SharedRecordHoldsAnotherLaunchsError_HealthyLaunchLeavesIt()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        Skip.If(DiffPaths.IsCudaCheckedBuild, "The checked build's Ptr launcher reads its own record.");
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        using var other = new GpuBuffer<int>(BlockSize);
        int[] dst = [5, 6];
        int[] src = [7, 8, 9];
        using (LaunchErrorRecords.HoldEveryRecordForTest())
        {
            // A Ptr launch of the release build leaves its record to a later synchronization
            LaunchEpochKernels.LaunchFillUnlessFailKernelPtr(1, other.ToProxy(), blockDimX: BlockSize,
                hStream: stream.Handle);
            CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(stream.Handle));
            ArrayReferenceLaunchKernels.LaunchAssignThenFailKernel(new int[BlockSize], src, ref dst,
                new int[BlockSize], blockDimX: BlockSize);
        }

        Assert.Same(src, dst);
        Assert.True(DeviceErrorSlot.TryConsumeSlot(out var left), "the other launch's error was taken");
        Assert.Equal((uint)GSharpErrorCode.SwitchExpression, left.Code & GSharpErrorMapper.ErrorCodeMask);
        Assert.Equal(1u, left.ThreadLinear & 0x3FFu);
    }

    // [WHY] A test scope restores what it replaced, so that an inner scope leaves the outer one's counter where it was
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SharedEpochs_NestedScope_OuterCounterContinuesAfterTheInnerOne()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        var epochs = new List<uint>();
        using var held = LaunchErrorRecords.HoldEveryRecordForTest();
        using var read = LaunchErrorRecords.BeforeSharedRecordReadForTest(epochs.Add);
        int[] dst = [5, 6];
        void Launch() => ArrayReferenceLaunchKernels.LaunchAssignThenFailKernel(new int[BlockSize], [7, 8], ref dst,
            new int[BlockSize], blockDimX: BlockSize);

        using (LaunchErrorRecords.SharedEpochsAfterForTest(0x7FFFF000u))
        {
            Launch();
            using (LaunchErrorRecords.SharedEpochsAfterForTest(0x7FFFE000u))
            {
                Launch();
            }

            Launch();
        }

        Assert.Equal([0xFFFFF001u, 0xFFFFE001u, 0xFFFFF002u], epochs);
    }

    // The threads of the first warp fail, the others pass
    private static int[] FailingKeys()
    {
        var keys = new int[BlockSize];
        Array.Fill(keys, ArrayReferenceLaunchKernels.FailKey, 0, WarpSize);
        return keys;
    }

    private static void AssertFailureTakenElsewhere(Exception? thrown, GSharpDeviceErrorSlot? consumed, uint epoch)
    {
        // The consumption took the record of this launch (its epoch, of the shared range): the switch expression of
        // AssignThenFailKernel failed. The case reached the window it is about.
        Assert.True(consumed.HasValue, $"nothing consumed the record of the launch; the launcher threw {thrown}");
        Assert.Equal(0x80000000u, epoch & 0x80000000u);
        Assert.Equal(epoch, consumed.Value.Epoch);
        var slot = consumed.Value;
        var recorded = Assert.IsType<SwitchExpressionException>(
            GSharpErrorMapper.CreateExceptionFromSlot(in slot, innerException: null));
        Assert.Contains(AssignThenFailSwitchSite, recorded.Message);
        var error = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(LaunchErrorRecords.FailedLaunchRecordTakenMessage(AssignThenFailName), error.Message);
        Assert.Contains("'ArrayReferenceLaunchKernels.AssignThenFailKernel'", error.Message);
    }

    // Runs launch with every record held, so that it records into the shared record, and consumes that record as the
    // synchronization of another launch would (DeviceErrorSlot.TryConsumeSlot) right before the launcher reads it.
    // [WHY] At that point, not on another thread: the order of the consumption and the launcher's read is then fixed,
    // and nothing runs past the end of the test.
    private static (Exception? Thrown, GSharpDeviceErrorSlot? Consumed, uint Epoch) LaunchWhileRecordIsTaken(
        Action launch)
    {
        GSharpDeviceErrorSlot? consumed = null;
        var epoch = 0u;
        using var held = LaunchErrorRecords.HoldEveryRecordForTest();
        using var taken = LaunchErrorRecords.BeforeSharedRecordReadForTest(launchEpoch =>
        {
            epoch = launchEpoch;
            if (DeviceErrorSlot.TryConsumeSlot(out var slot))
            {
                consumed = slot;
            }
        });
        var thrown = Record.Exception(launch);
        return (thrown, consumed, epoch);
    }

    // Runs launch while the stream is being captured, and counts the nodes of the graph the capture made
    private static (Exception? Thrown, nuint Nodes) CaptureAndCountNodes(CudaStream stream, Action launch)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream.Handle, CUstreamCaptureMode.ThreadLocal));
        var thrown = Record.Exception(launch);
        var ended = CudaDriverApi.cuStreamEndCapture(stream.Handle, out var graph);
        nuint nodes = 0;
        // [WHY] The graph is destroyed before any result is checked; a capture that the launch invalidated ends with
        // an error and no graph
        var counted = graph == IntPtr.Zero
            ? CUresult.CudaSuccess
            : CudaDriverApi.cuGraphGetNodes(graph, IntPtr.Zero, ref nodes);
        var destroyed = graph == IntPtr.Zero ? CUresult.CudaSuccess : CudaDriverApi.cuGraphDestroy(graph);
        CudaException.ThrowIfError(ended);
        CudaException.ThrowIfError(counted);
        CudaException.ThrowIfError(destroyed);
        return (thrown, nodes);
    }
}
