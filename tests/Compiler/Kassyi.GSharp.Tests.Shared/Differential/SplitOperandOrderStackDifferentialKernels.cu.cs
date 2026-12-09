using Kassyi.GSharp.Core;
#if GSHARP_BOTH_STACKS
using System;
#endif

namespace Kassyi.GSharp.Tests.Shared.Differential;

#if GSHARP_BOTH_STACKS
/// <summary>A struct with one field, the location that a returned reference selects.</summary>
public struct StackOrderPlain
{
    public int X;
}

[System.Runtime.CompilerServices.InlineArray(4)]
public struct StackOrderInlineInt4
{
    private int _element0;
}

/// <summary>A struct whose method changes it, so a call on a returned reference needs the address of the location.</summary>
public partial struct StackOrderCounter
{
    public int Total;

    [GpuDeviceFunction]
    public void Add(int v)
    {
        Total += v;
    }
}

/// <summary>A ref struct with a span field.</summary>
public ref struct StackOrderSpanHolder
{
    public Span<int> S;
}

/// <summary>A struct with an inline array, whose element is the location that a returned reference selects.</summary>
public struct StackOrderInlineHolder
{
    public StackOrderInlineInt4 Buffer;
}

#endif
/// <summary>
/// Kernels whose statements select a location by a call that returns a reference, or make a span by a call, before an
/// operand that holds a split point: C# selects the location and makes the span first, and the operands after them
/// (which write the log of the thread) run later, so the log of each thread tells the order. The state machine cannot
/// keep a reference or a span in its frame, so these kernels are built only with both CPU paths on stacks, where the
/// reference or the span lives in a local of the body. Every thread works on its own element and every barrier is
/// reached by every thread of the block, so the C# of each thread alone defines the result. Each kernel has a twin that
/// reads <c>Warp.ActiveMask()</c> first, which puts it on the structured passes of the stack models.
/// </summary>
[SkipSnapshotConsistency("Built only with both CPU paths on stacks, where the state machine would reject it")]
public static partial class SplitOperandOrderStackDifferentialKernels
{
#if GSHARP_BOTH_STACKS
    public const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static uint Mask() => Warp.ActiveMask();

    [GpuDeviceFunction]
    public static void AddAfterBarrier(ref int target, int v)
    {
        Gpu.SyncThreads();
        target += 1000 + v;
    }

    [GpuDeviceFunction]
    public static void ReadInAfterBarrier(in int p, int q, int[] result)
    {
        Gpu.SyncThreads();
        result[ThreadIndex.X] = p * 10000 + q;
    }

    [GpuDeviceFunction]
    public static ref bool GetFlag(ref bool flag, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref flag;
    }

    [GpuDeviceFunction]
    public static ref int GetSlot(ref int slot, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref slot;
    }

    [GpuDeviceFunction]
    public static ref readonly int GetReadOnlySlot(ref int slot, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref slot;
    }

    [GpuDeviceFunction]
    public static ref StackOrderPlain GetHolder(ref StackOrderPlain holder, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref holder;
    }

    [GpuDeviceFunction]
    public static ref StackOrderCounter GetCounter(ref StackOrderCounter counter, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref counter;
    }

    [GpuDeviceFunction]
    public static ref StackOrderInlineHolder SelectInlineHolder(ref StackOrderInlineHolder holder) => ref holder;

    [GpuDeviceFunction]
    public static bool Left(int[] log, int i)
    {
        log[i] = log[i] * 10 + 2;
        return true;
    }

    [GpuDeviceFunction]
    public static bool Right(int[] log, int i)
    {
        Gpu.SyncThreads();
        log[i] = log[i] * 10 + 3;
        return true;
    }

    [GpuDeviceFunction]
    public static int ReduceLog(int[] log, int i)
    {
        Gpu.SyncThreads();
        log[i] = log[i] * 10 + 2;
        return 7;
    }

    [GpuDeviceFunction]
    public static int LogValue(int[] log, int i)
    {
        log[i] = log[i] * 10 + 2;
        return 0;
    }

    [GpuDeviceFunction]
    public static int Bump(ref int log)
    {
        log += 1;
        return 1;
    }

    // A reference returned by a call is the target of an assignment whose value holds a split on the right of &&
    [GpuKernel]
    public static void RefCallTargetKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        bool flag = false;
        GetFlag(ref flag, log, i) = Left(log, i) && Right(log, i);
        result[i] = flag ? 1 : 0;
    }

    [GpuKernel]
    public static void RefCallTargetWithMaskKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = ThreadIndex.X;
        bool flag = false;
        GetFlag(ref flag, log, i) = Left(log, i) && Right(log, i);
        result[i] = flag ? 1 : 0;
    }

    // The mask is read in a device function, which the stack models find through the call
    [GpuKernel]
    public static void RefCallTargetTransitiveKernel(int[] log, int[] result)
    {
        if (Mask() == 0u)
        {
            return;
        }

        int i = ThreadIndex.X;
        bool flag = false;
        GetFlag(ref flag, log, i) = Left(log, i) && Right(log, i);
        result[i] = flag ? 1 : 0;
    }

    // The same statement in a branch of an if: the reference belongs to the branch
    [GpuKernel]
    public static void RefCallTargetInABranchWithMaskKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = ThreadIndex.X;
        bool flag = false;
        if (i >= 0)
        {
            GetFlag(ref flag, log, i) = Left(log, i) && Right(log, i);
        }

        result[i] = flag ? 1 : 0;
    }

    // A field of a returned reference is the target of an assignment whose value holds a split
    [GpuKernel]
    public static void RefCallFieldTargetKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        StackOrderPlain holder = default;
        GetHolder(ref holder, log, t).X = ReduceLog(log, t);
        result[t] = holder.X;
    }

    [GpuKernel]
    public static void RefCallFieldTargetWithMaskKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        StackOrderPlain holder = default;
        GetHolder(ref holder, log, t).X = ReduceLog(log, t);
        result[t] = holder.X;
    }

    // A field of a returned reference is passed by reference to a call that splits
    [GpuKernel]
    public static void RefCallFieldArgumentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        StackOrderPlain holder = default;
        AddAfterBarrier(ref GetHolder(ref holder, log, t).X, LogValue(log, t));
        result[t] = holder.X;
    }

    [GpuKernel]
    public static void RefCallFieldArgumentWithMaskKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        StackOrderPlain holder = default;
        AddAfterBarrier(ref GetHolder(ref holder, log, t).X, LogValue(log, t));
        result[t] = holder.X;
    }

    // A returned reference is the target of a compound assignment whose value holds a split
    [GpuKernel]
    public static void RefCallCompoundTargetKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        int slot = 0;
        GetSlot(ref slot, log, i) += ReduceLog(log, i);
        result[i] = slot;
    }

    [GpuKernel]
    public static void RefCallCompoundTargetWithMaskKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = ThreadIndex.X;
        int slot = 0;
        GetSlot(ref slot, log, i) += ReduceLog(log, i);
        result[i] = slot;
    }

    // An element of an inline array, of a returned reference, is passed by reference to a call that splits, and the
    // argument after it writes the variable that selects the element
    [GpuKernel]
    public static void InlineArrayElementArgumentKernel(int[] result)
    {
        StackOrderInlineHolder holder = default;
        int j = ThreadIndex.X;
        AddAfterBarrier(ref SelectInlineHolder(ref holder).Buffer[0], j++);
        result[ThreadIndex.X] = holder.Buffer[0] * 100 + j;
    }

    [GpuKernel]
    public static void InlineArrayElementArgumentWithMaskKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        StackOrderInlineHolder holder = default;
        int j = ThreadIndex.X;
        AddAfterBarrier(ref SelectInlineHolder(ref holder).Buffer[0], j++);
        result[ThreadIndex.X] = holder.Buffer[0] * 100 + j;
    }

    // A reference returned as ref readonly, passed as an in argument to a call that splits
    [GpuKernel]
    public static void RefReadOnlyCallArgumentKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        int slot = 5;
        ReadInAfterBarrier(in GetReadOnlySlot(ref slot, log, i), LogValue(log, i), result);
    }

    [GpuKernel]
    public static void RefReadOnlyCallArgumentWithMaskKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = ThreadIndex.X;
        int slot = 5;
        ReadInAfterBarrier(in GetReadOnlySlot(ref slot, log, i), LogValue(log, i), result);
    }

    // The span that a call makes is the receiver of a call whose argument holds a split: AsSpan(1) is {20, 30, 40}, and
    // the shuffle reads the log after the call has written it
    [GpuKernel]
    public static void SpanReceiverOfASplitArgumentKernel(int[] data, int[] result)
    {
        int t = ThreadIndex.X;
        int log = 0;
        int v = data.AsSpan(Bump(ref log)).Slice(Warp.ShuffleSync(Full, log, 0), 1)[0];
        result[t] = v;
    }

    [GpuKernel]
    public static void SpanReceiverOfASplitArgumentWithMaskKernel(int[] data, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int log = 0;
        int v = data.AsSpan(Bump(ref log)).Slice(Warp.ShuffleSync(Full, log, 0), 1)[0];
        result[t] = v;
    }

    // The indices of a span element write what the span reads: the span starts at t - 0, so the element is result[t]
    [GpuKernel]
    public static void SpanIndexWritesReceiverKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int log = 0;
        result.AsSpan(t - log)[Bump(ref log) - 1] = Warp.ShuffleSync(Full, log, 0);
    }

    [GpuKernel]
    public static void SpanIndexWritesReceiverWithMaskKernel(int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int log = 0;
        result.AsSpan(t - log)[Bump(ref log) - 1] = Warp.ShuffleSync(Full, log, 0);
    }

    // A reference returned by a call is the receiver of a call that changes the struct, and the argument holds a split
    [GpuKernel]
    public static void RefCallReceiverKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        StackOrderCounter counter = default;
        GetCounter(ref counter, log, t).Add(ReduceLog(log, t));
        result[t] = counter.Total;
    }

    [GpuKernel]
    public static void RefCallReceiverWithMaskKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        StackOrderCounter counter = default;
        GetCounter(ref counter, log, t).Add(ReduceLog(log, t));
        result[t] = counter.Total;
    }

    // A returned reference is passed to an in parameter without the in modifier, and the argument after it holds a split
    [GpuKernel]
    public static void RefCallInArgumentKernel(int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        int slot = 5;
        ReadInAfterBarrier(GetSlot(ref slot, log, i), LogValue(log, i), result);
    }

    [GpuKernel]
    public static void RefCallInArgumentWithMaskKernel(int[] log, int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int i = ThreadIndex.X;
        int slot = 5;
        ReadInAfterBarrier(GetSlot(ref slot, log, i), LogValue(log, i), result);
    }

    // The index of a span element reassigns the span variable: C# calls the indexer on the variable after the index, so
    // the element is of the new span, the log, and the result keeps its 0
    [GpuKernel]
    public static void SpanIndexReassignsSpanKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> s = result.AsSpan(t, 1);
        s[(s = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void SpanIndexReassignsSpanWithMaskKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        Span<int> s = result.AsSpan(t, 1);
        s[(s = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    // An argument reassigns the span variable that is the receiver of the call: C# passes the variable by reference, so
    // the call reads the new span, the log, and the result keeps its 0
    [GpuKernel]
    public static void SpanReceiverReassignedByArgumentWithMaskKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        Span<int> s = result.AsSpan(t, 1);
        s.Slice((s = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    // The receiver is a field of a ref struct variable: C# passes the field by address, so the call reads the new span
    [GpuKernel]
    public static void FieldReceiverReassignedByArgumentWithMaskKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        StackOrderSpanHolder h = default;
        h.S = result.AsSpan(t, 1);
        h.S.Slice((h.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    // The receiver is a ref local whose span an argument assigns: C# passes the span the ref local refers to by address,
    // so the call reads the assigned span
    [GpuKernel]
    public static void RefLocalSpanReceiverWrittenByArgumentWithMaskKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        Span<int> s = result.AsSpan(t, 1);
        ref Span<int> r = ref s;
        r.Slice((s = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }
#endif
}
