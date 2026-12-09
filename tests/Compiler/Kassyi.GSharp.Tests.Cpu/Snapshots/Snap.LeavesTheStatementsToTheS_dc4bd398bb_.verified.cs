public class IrSplitLowering_Snapshot
{
    // Gpu.SyncThreads(); -> written by the IR
    public void SuspendValue()
{
    Gpu.SyncThreads();
    return v;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void AddAfterBarrier()
{
    Gpu.SyncThreads();
    target += 1000 + v;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void ReadInAfterBarrier()
{
    Gpu.SyncThreads();
    result[ThreadIndex.X] = p * 10000 + q;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void Right()
{
    Gpu.SyncThreads();
    log[i] = log[i] * 10 + 3;
    return true;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void ReduceLog()
{
    Gpu.SyncThreads();
    log[i] = log[i] * 10 + 2;
    return 7;
}

    // GetSlot(values, log, i) = Left(log, i) && Right(log, i); -> fallback LocationNotRebuildable
    public void RefCallTarget()
{
    int i = ThreadIndex.X;
    var __gsharp_cond_temp_0 = Left(log, i);
    if (__gsharp_cond_temp_0)
    {
        var __gsharp_call_temp_0 = Right(log, i);
        __gsharp_cond_temp_0 = __gsharp_call_temp_0;
    }

    GetSlot(values, log, i) = __gsharp_cond_temp_0;
}

    // GetHolder(holders, log, t).X = ReduceLog(log, t); -> fallback LocationNotRebuildable
    public void RefCallFieldTarget()
{
    int t = ThreadIndex.X;
    var __gsharp_call_temp_0 = ReduceLog(log, t);
    GetHolder(holders, log, t).X = __gsharp_call_temp_0;
}

    // AddAfterBarrier(ref GetHolder(holders, log, t).X, LogValue(log, t)); -> fallback LocationNotRebuildable
    public void RefCallFieldArgument()
{
    int t = ThreadIndex.X;
    var __gsharp_arg_temp_0 = LogValue(log, t);
    AddAfterBarrier(ref GetHolder(holders, log, t).X, __gsharp_arg_temp_0);
}

    // GetSlotInt(values, log, i) += ReduceLog(log, i); -> fallback LocationNotRebuildable
    public void RefCallCompoundTarget()
{
    int i = ThreadIndex.X;
    var __gsharp_call_temp_0 = ReduceLog(log, i);
    GetSlotInt(values, log, i) += __gsharp_call_temp_0;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void AddMiddle()
{
    Gpu.SyncThreads();
    middle += first + last;
}

    // AddMiddle(GetSlotInt(values, log, i) += ReduceLog(log, i), ref GetSlotInt(values, log, i + 1), SuspendValue(i)); -> fallback LocationNotRebuildable
    public void RefArgumentAfterACompoundStore()
{
    int i = ThreadIndex.X;
    var __gsharp_call_temp_0 = ReduceLog(log, i);
    var __gsharp_arg_temp_1 = GetSlotInt(values, log, i) += __gsharp_call_temp_0;
    var __gsharp_call_temp_2 = SuspendValue(i);
    AddMiddle(__gsharp_arg_temp_1, ref GetSlotInt(values, log, i + 1), __gsharp_call_temp_2);
}

    // AddAfterBarrier(ref SelectInlineHolder(holders, j).Buffer[0], j++); -> fallback LocationNotRebuildable
    public void InlineArrayElementArgument()
{
    int j = ThreadIndex.X;
    var __gsharp_arg_temp_0 = j++;
    AddAfterBarrier(ref SelectInlineHolder(holders, j).Buffer[0], __gsharp_arg_temp_0);
    result[ThreadIndex.X] = holders[ThreadIndex.X].Buffer[0] * 100 + j;
}

    // AddAfterBarrier(ref holder.Current, holder.Index++); -> fallback LocationNotRebuildable
    public void RefPropertyArgument()
{
    RefHolder holder;
    holder.Data = data;
    holder.Index = ThreadIndex.X * 2;
    var __gsharp_arg_temp_0 = holder.Index++;
    AddAfterBarrier(ref holder.Current, __gsharp_arg_temp_0);
}

    // AddAfterBarrier(ref holder[holder.Index], holder.Index++); -> fallback LocationNotRebuildable
    public void RefIndexerArgument()
{
    RefHolder holder;
    holder.Data = data;
    holder.Index = ThreadIndex.X * 2;
    var __gsharp_arg_temp_0 = holder.Index;
    var __gsharp_arg_temp_1 = holder.Index++;
    AddAfterBarrier(ref holder[__gsharp_arg_temp_0], __gsharp_arg_temp_1);
}

    // ReadInAfterBarrier(in GetReadOnlySlot(values, log, i), LogValue(log, i), result); -> fallback LocationNotRebuildable
    public void RefReadOnlyCallArgument()
{
    int i = ThreadIndex.X;
    var __gsharp_arg_temp_0 = LogValue(log, i);
    ReadInAfterBarrier(in GetReadOnlySlot(values, log, i), __gsharp_arg_temp_0, result);
}

    // GetSlot(values, log, i) = Left(log, i) && Right(log, i); -> fallback LocationNotRebuildable
    public void RefCallTargetInABranch()
{
    int i = ThreadIndex.X;
    if (i >= 0)
    {
        var __gsharp_cond_temp_0 = Left(log, i);
        if (__gsharp_cond_temp_0)
        {
            var __gsharp_call_temp_0 = Right(log, i);
            __gsharp_cond_temp_0 = __gsharp_call_temp_0;
        }

        GetSlot(values, log, i) = __gsharp_cond_temp_0;
    }
}

    // int v = data.AsSpan(Bump(ref log)).Slice(Warp.ShuffleSync(0xFFFFFFFFu, log, 0), 1)[0]; -> fallback RefLikeOperand
    public void SpanReceiverOfASplitArgument()
{
    int log = 0;
    var __gsharp_warp_temp_0 = Warp.ShuffleSync(0xFFFFFFFFu, log, 0);
    int v = data.AsSpan(Bump(ref log)).Slice(__gsharp_warp_temp_0, 1)[0];
    result[ThreadIndex.X] = v;
}

    // result.AsSpan(t - log)[Bump(ref log) - 1] = Warp.ShuffleSync(0xFFFFFFFFu, log, 0); -> fallback RefLikeOperand
    public void SpanIndexWritesReceiver()
{
    int t = ThreadIndex.X;
    int log = 0;
    var __gsharp_warp_temp_0 = Warp.ShuffleSync(0xFFFFFFFFu, log, 0);
    result.AsSpan(t - log)[Bump(ref log) - 1] = __gsharp_warp_temp_0;
}

    // GetCounter(counters, log, t).Add(ReduceLog(log, t)); -> fallback LocationNotRebuildable
    public void RefCallReceiver()
{
    int t = ThreadIndex.X;
    var __gsharp_call_temp_0 = ReduceLog(log, t);
    GetCounter(counters, log, t).Add(__gsharp_call_temp_0);
}

    // ReadInAfterBarrier(GetSlotInt(values, log, i), LogValue(log, i), result); -> fallback LocationNotRebuildable
    public void RefCallInArgument()
{
    int i = ThreadIndex.X;
    var __gsharp_arg_temp_0 = LogValue(log, i);
    ReadInAfterBarrier(GetSlotInt(values, log, i), __gsharp_arg_temp_0, result);
}

    // s[(s = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0); -> written by the IR
    public void SpanIndexReassignsSpan()
{
    int t = ThreadIndex.X;
    Span<int> s = result.AsSpan(t, 1);
    var __gsharp_arg_temp_0 = (s = log.AsSpan(t, 1)).Length - 1;
    {
        var __gsharp_arg_temp_1 = s[__gsharp_arg_temp_0];
    }

    var __gsharp_warp_temp_2 = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    s[__gsharp_arg_temp_0] = __gsharp_warp_temp_2;
}

    // s.Slice((s = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5; -> fallback RefLikeOperand
    public void SpanReceiverReassignedByArgument()
{
    int t = ThreadIndex.X;
    Span<int> s = result.AsSpan(t, 1);
    var __gsharp_arg_temp_0 = (s = log.AsSpan(t, 1)).Length;
    var __gsharp_warp_temp_1 = Warp.ShuffleSync(0xFFFFFFFFu, 1, 0);
    s.Slice(__gsharp_arg_temp_0 - __gsharp_warp_temp_1, 1)[0] = 5;
}

    // r.Slice((r = ref s2).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5; -> fallback RefLikeOperand
    public void RefLocalSpanReceiverReassignedByArgument()
{
    int t = ThreadIndex.X;
    Span<int> s = result.AsSpan(t, 1);
    Span<int> s2 = log.AsSpan(t, 1);
    ref Span<int> r = ref s;
    var __gsharp_arg_temp_0 = (r = ref s2).Length;
    var __gsharp_warp_temp_1 = Warp.ShuffleSync(0xFFFFFFFFu, 1, 0);
    r.Slice(__gsharp_arg_temp_0 - __gsharp_warp_temp_1, 1)[0] = 5;
}

    // r.Slice((s = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5; -> fallback RefLikeOperand
    public void RefLocalSpanReceiverWrittenByArgument()
{
    int t = ThreadIndex.X;
    Span<int> s = result.AsSpan(t, 1);
    ref Span<int> r = ref s;
    var __gsharp_arg_temp_0 = (s = log.AsSpan(t, 1)).Length;
    var __gsharp_warp_temp_1 = Warp.ShuffleSync(0xFFFFFFFFu, 1, 0);
    r.Slice(__gsharp_arg_temp_0 - __gsharp_warp_temp_1, 1)[0] = 5;
}

    // AddAfterBarrier(ref GetSlotInt(values, log, SuspendValue(ThreadIndex.X)), 1); -> fallback LocationNotRebuildable
    public void RefCallHoldsASplit()
{
    var __gsharp_arg_temp_0 = ThreadIndex.X;
    var __gsharp_call_temp_1 = SuspendValue(__gsharp_arg_temp_0);
    AddAfterBarrier(ref GetSlotInt(values, log, __gsharp_call_temp_1), 1);
}
}
