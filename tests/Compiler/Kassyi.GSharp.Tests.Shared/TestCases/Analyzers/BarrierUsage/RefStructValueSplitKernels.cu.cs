using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class RefStructValueSplitKernels
{
    [GpuDeviceFunction]
    public static int Bump(ref int log)
    {
        log += 1;
        return 1;
    }

    [GpuDeviceFunction]
    public static int Reduce(int[] shared)
    {
        shared[ThreadIndex.X] = 100;
        Gpu.SyncThreads();
        return 1;
    }

    [GpuDeviceFunction]
    public static int ReadSpan(Span<int> span, int value) => span[0] + value;

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SliceReceiverKernel(int[] data, int[] result)
    {
        int log = 0;
        // GSH0062 on the CPU dialects: the span is evaluated first and the shuffle splits the state machine after it
        int v = data.AsSpan(Bump(ref log)).Slice(Warp.ShuffleSync(0xFFFFFFFFu, log, 0), 1)[0];
        result[ThreadIndex.X] = v;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SliceReceiverSuspendingKernel(int[] data, int[] result)
    {
        // GSH0062: a device function that reaches a barrier splits it too
        int v = data.AsSpan(1).Slice(Reduce(data), 1)[0];
        result[ThreadIndex.X] = v;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void EarlierArgumentKernel(int[] data, int[] result)
    {
        // GSH0062: an earlier argument is a span that the split would have to carry
        result[ThreadIndex.X] = ReadSpan(data.AsSpan(1), Reduce(data));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void AllowedKernel(int[] data, int[] result)
    {
        int log = ThreadIndex.X;
        // The split comes before the span is made
        int a = data.AsSpan(Warp.ShuffleSync(0xFFFFFFFFu, log, 0)).Slice(1, 1)[0];
        // The span is read before the split and only its length is kept
        int b = data.AsSpan(1).Length + Reduce(data);
        // No split in the expression
        int c = data.AsSpan(1).Slice(log, 1)[0];
        // The span is a value that a call returns, but the split is in another expression
        int d = ReadSpan(data.AsSpan(1), log) + Reduce(data);
        result[ThreadIndex.X] = a + b + c + d;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void TwoSplitsAfterSpanKernel(int[] data, int[] result)
    {
        // GSH0062 once, at the span: the first split reports it
        result[ThreadIndex.X] = ReadSpan(data.AsSpan(1), Reduce(data) + Reduce(data));
    }
}
