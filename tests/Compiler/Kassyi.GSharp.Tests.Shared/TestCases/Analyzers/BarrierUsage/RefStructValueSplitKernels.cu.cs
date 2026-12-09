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

    [GpuDeviceFunction]
    public static int Apply(Func<int> body) => body();

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void NamedArgumentKernel(int[] data, int[] result)
    {
        // GSH0062 at the span only, not at the name of the argument
        result[ThreadIndex.X] = ReadSpan(span: data.AsSpan(1), value: Reduce(data));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ConditionalBranchKernel(int[] data, int[] result)
    {
        bool first = ThreadIndex.X > 0;
        // Only one branch of ?: runs, so a span in the other branch is not held while the split runs
        result[ThreadIndex.X] = ReadSpan(first ? data.AsSpan(1) : data.AsSpan(Reduce(data)), 0);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void LambdaSplitKernel(int[] data, int[] result)
    {
        // GSH0062 once, at the call in the lambda; the span is not reported on top of it
        result[ThreadIndex.X] = ReadSpan(data.AsSpan(1), Apply(() => Reduce(data)));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SpanVariableChainKernel(int[] data, int[] result)
    {
        Span<int> span = data;
        // GSH0039 for the variable; the value that Slice(1) returns is reported on its own
        result[ThreadIndex.X] = span.Slice(1).Slice(Reduce(data), 1)[0];
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SetterTargetNotHeldKernel(SpanSink sink, int[] data)
    {
        // Not reported: the setter target is not a value that C# holds, and the span is made after the split
        sink.Value = data.AsSpan(Reduce(data));
    }
}

public struct SpanSink
{
    private int _length;

    public Span<int> Value
    {
        get => default;
        set => _length = value.Length;
    }
}
