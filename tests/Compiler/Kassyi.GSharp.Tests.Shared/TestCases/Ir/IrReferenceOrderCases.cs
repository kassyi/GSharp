using System;
using Kassyi.GSharp.Core;

namespace IrReferenceOrderCases;

public struct Plain
{
    public int X;
}

public partial struct Counter
{
    public int Total;

    [GpuDeviceFunction]
    public void Add(int v)
    {
        Total += v;
    }
}

[System.Runtime.CompilerServices.InlineArray(4)]
public struct InlineInt4
{
    private int _element0;
}

public struct InlineHolder
{
    public InlineInt4 Buffer;
}

public struct RefHolder
{
    public int[] Data;
    public int Index;

    public ref int Current => ref Data[Index];

    public ref int this[int i] => ref Data[i];
}

// A location that a call, a property or an indexer selects, and a span that a call makes, are evaluated before the
// operands after them: each kernel ends with the statement the test plans; the split points are device functions that
// suspend (they reach a barrier)
public static class Cases
{
    [GpuDeviceFunction]
    public static int SuspendValue(int v)
    {
        Gpu.SyncThreads();
        return v;
    }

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
    public static ref bool GetSlot(bool[] values, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref values[i];
    }

    [GpuDeviceFunction]
    public static ref int GetSlotInt(int[] values, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref values[i];
    }

    [GpuDeviceFunction]
    public static ref readonly int GetReadOnlySlot(int[] values, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref values[i];
    }

    [GpuDeviceFunction]
    public static ref Plain GetHolder(Plain[] holders, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref holders[i];
    }

    [GpuDeviceFunction]
    public static ref Counter GetCounter(Counter[] counters, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref counters[i];
    }

    [GpuDeviceFunction]
    public static ref InlineHolder SelectInlineHolder(InlineHolder[] holders, int index) => ref holders[index];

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

    // A reference returned by a call is the target of an assignment whose value holds a split
    [GpuKernel]
    public static void RefCallTarget(bool[] values, int[] log)
    {
        int i = ThreadIndex.X;
        GetSlot(values, log, i) = Left(log, i) && Right(log, i);
    }

    // A field of a returned reference is the target
    [GpuKernel]
    public static void RefCallFieldTarget(Plain[] holders, int[] log)
    {
        int t = ThreadIndex.X;
        GetHolder(holders, log, t).X = ReduceLog(log, t);
    }

    // A field of a returned reference is passed by reference to a call that splits
    [GpuKernel]
    public static void RefCallFieldArgument(Plain[] holders, int[] log)
    {
        int t = ThreadIndex.X;
        AddAfterBarrier(ref GetHolder(holders, log, t).X, LogValue(log, t));
    }

    // A returned reference is the target of a compound assignment whose value holds a split
    [GpuKernel]
    public static void RefCallCompoundTarget(int[] values, int[] log)
    {
        int i = ThreadIndex.X;
        GetSlotInt(values, log, i) += ReduceLog(log, i);
    }

    [GpuDeviceFunction]
    public static void AddMiddle(int first, ref int middle, int last)
    {
        Gpu.SyncThreads();
        middle += first + last;
    }

    // A compound assignment that holds a split is stored before a returned reference that comes after it
    [GpuKernel]
    public static void RefArgumentAfterACompoundStore(int[] values, int[] log)
    {
        int i = ThreadIndex.X;
        AddMiddle(GetSlotInt(values, log, i) += ReduceLog(log, i), ref GetSlotInt(values, log, i + 1), SuspendValue(i));
    }

    // An element of an inline array, of a returned reference, is passed by reference to a call that splits
    [GpuKernel]
    public static void InlineArrayElementArgument(InlineHolder[] holders, int[] result)
    {
        int j = ThreadIndex.X;
        AddAfterBarrier(ref SelectInlineHolder(holders, j).Buffer[0], j++);
        result[ThreadIndex.X] = holders[ThreadIndex.X].Buffer[0] * 100 + j;
    }

    // A property that returns a reference, passed by reference to a call that splits
    [GpuKernel]
    public static void RefPropertyArgument(int[] data)
    {
        RefHolder holder;
        holder.Data = data;
        holder.Index = ThreadIndex.X * 2;
        AddAfterBarrier(ref holder.Current, holder.Index++);
    }

    // An indexer that returns a reference, passed by reference to a call that splits
    [GpuKernel]
    public static void RefIndexerArgument(int[] data)
    {
        RefHolder holder;
        holder.Data = data;
        holder.Index = ThreadIndex.X * 2;
        AddAfterBarrier(ref holder[holder.Index], holder.Index++);
    }

    // A reference returned as ref readonly, passed as an in argument to a call that splits
    [GpuKernel]
    public static void RefReadOnlyCallArgument(int[] values, int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        ReadInAfterBarrier(in GetReadOnlySlot(values, log, i), LogValue(log, i), result);
    }

    // A reference selected in a branch of an if: the temporary of the reference belongs to the branch
    [GpuKernel]
    public static void RefCallTargetInABranch(bool[] values, int[] log)
    {
        int i = ThreadIndex.X;
        if (i >= 0)
        {
            GetSlot(values, log, i) = Left(log, i) && Right(log, i);
        }
    }

    // The span that a call makes is the receiver of a call whose argument holds a split
    [GpuKernel]
    public static void SpanReceiverOfASplitArgument(int[] data, int[] result)
    {
        int log = 0;
        int v = data.AsSpan(Bump(ref log)).Slice(Warp.ShuffleSync(0xFFFFFFFFu, log, 0), 1)[0];
        result[ThreadIndex.X] = v;
    }

    // The indices of a span element write what the span reads: the span is made first, from the old value
    [GpuKernel]
    public static void SpanIndexWritesReceiver(int[] result)
    {
        int t = ThreadIndex.X;
        int log = 0;
        result.AsSpan(t - log)[Bump(ref log) - 1] = Warp.ShuffleSync(0xFFFFFFFFu, log, 0);
    }

    // A returned reference is the receiver of a call that changes the struct, and the argument holds a split
    [GpuKernel]
    public static void RefCallReceiver(Counter[] counters, int[] log)
    {
        int t = ThreadIndex.X;
        GetCounter(counters, log, t).Add(ReduceLog(log, t));
    }

    // A returned reference is passed to an in parameter without the in modifier, and the argument after it holds a split
    [GpuKernel]
    public static void RefCallInArgument(int[] values, int[] log, int[] result)
    {
        int i = ThreadIndex.X;
        ReadInAfterBarrier(GetSlotInt(values, log, i), LogValue(log, i), result);
    }

    // The index of a span element reassigns the span variable: C# calls the indexer on the variable after the index
    [GpuKernel]
    public static void SpanIndexReassignsSpan(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> s = result.AsSpan(t, 1);
        s[(s = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    // An argument reassigns the span variable that is the receiver of the call: C# passes the variable by address, so
    // the call reads the new span
    [GpuKernel]
    public static void SpanReceiverReassignedByArgument(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> s = result.AsSpan(t, 1);
        s.Slice((s = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    // The span receiver is a ref local that an argument makes refer to another span: C# binds the receiver to the span
    // the ref local referred to before the arguments
    [GpuKernel]
    public static void RefLocalSpanReceiverReassignedByArgument(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> s = result.AsSpan(t, 1);
        Span<int> s2 = log.AsSpan(t, 1);
        ref Span<int> r = ref s;
        r.Slice((r = ref s2).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    // The span receiver is a ref local whose span an argument assigns: C# passes the span the ref local refers to by
    // address, so the call reads the assigned span
    [GpuKernel]
    public static void RefLocalSpanReceiverWrittenByArgument(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> s = result.AsSpan(t, 1);
        ref Span<int> r = ref s;
        r.Slice((s = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    // The location holds a split itself: neither form keeps a reference to a location that is not evaluated yet
    [GpuKernel]
    public static void RefCallHoldsASplit(int[] values, int[] log)
    {
        AddAfterBarrier(ref GetSlotInt(values, log, SuspendValue(ThreadIndex.X)), 1);
    }
}
