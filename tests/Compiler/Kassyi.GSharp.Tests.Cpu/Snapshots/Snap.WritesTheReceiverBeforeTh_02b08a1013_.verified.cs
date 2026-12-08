public class IrSplitLowering_Snapshot
{
    // Gpu.SyncThreads(); -> written by the IR
    public void SuspendingAdd()
{
    Gpu.SyncThreads();
    X += v;
    return X;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void SuspendingCombine()
{
    Gpu.SyncThreads();
    X += other.X;
    return X;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void Suspend()
{
    Gpu.SyncThreads();
    return 5;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void SuspendValue()
{
    Gpu.SyncThreads();
    return v;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void SetAfterBarrier()
{
    Gpu.SyncThreads();
    target = v;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void AddAfterBarrier()
{
    Gpu.SyncThreads();
    target += 1000 + v;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void ReplaceArrayAndReturnZero()
{
    Gpu.SyncThreads();
    target = replacement;
    return 0;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void WriteOutThenRead()
{
    target = 99;
    Gpu.SyncThreads();
    result[ThreadIndex.X] = first * 100 + second + third;
}

    // AddAfterBarrier(ref d[ReplaceArrayAndReturnZero(ref d, other) + ThreadIndex.X], 1); -> written by the IR
    public void IndexCallReplacesArray()
{
    int[] d = data;
    var __gsharp_arg_temp_0 = d;
    var __gsharp_call_temp_1 = ReplaceArrayAndReturnZero(ref d, other);
    var __gsharp_arg_temp_2 = __gsharp_call_temp_1 + ThreadIndex.X;
    {
        var __gsharp_arg_temp_3 = __gsharp_arg_temp_0[__gsharp_arg_temp_2];
    }

    AddAfterBarrier(ref __gsharp_arg_temp_0[__gsharp_arg_temp_2], 1);
}

    // SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5); -> written by the IR
    public void IndexWritesReceiver()
{
    int t = ThreadIndex.X;
    int[] d = data;
    var __gsharp_arg_temp_0 = d;
    var __gsharp_arg_temp_1 = (d = other).Length - other.Length + t;
    {
        var __gsharp_arg_temp_2 = __gsharp_arg_temp_0[__gsharp_arg_temp_1];
    }

    SetAfterBarrier(ref __gsharp_arg_temp_0[__gsharp_arg_temp_1], 5);
}

    // d[(d = other).Length - other.Length + t] = Suspend(); -> written by the IR
    public void IndexWritesReceiverOfAssignment()
{
    int t = ThreadIndex.X;
    int[] d = data;
    var __gsharp_arg_temp_0 = d;
    var __gsharp_arg_temp_1 = (d = other).Length - other.Length + t;
    var __gsharp_call_temp_2 = Suspend();
    __gsharp_arg_temp_0[__gsharp_arg_temp_1] = __gsharp_call_temp_2;
}

    // d[(d = other).Length - other.Length + t] += Suspend(); -> written by the IR
    public void IndexWritesReceiverOfCompound()
{
    int t = ThreadIndex.X;
    int[] d = data;
    var __gsharp_arg_temp_0 = d;
    var __gsharp_arg_temp_1 = (d = other).Length - other.Length + t;
    var __gsharp_arg_temp_2 = __gsharp_arg_temp_0[__gsharp_arg_temp_1];
    var __gsharp_call_temp_3 = Suspend();
    __gsharp_arg_temp_2 += __gsharp_call_temp_3;
    __gsharp_arg_temp_0[__gsharp_arg_temp_1] = __gsharp_arg_temp_2;
}

    // SetAfterBarrier(ref d[t], 5); -> written by the IR
    public void PureIndex()
{
    int t = ThreadIndex.X;
    int[] d = data;
    {
        var __gsharp_arg_temp_0 = d[t];
    }

    SetAfterBarrier(ref d[t], 5);
}

    // SetAfterBarrier(ref d[u = t], 5); -> written by the IR
    public void IndexWritesAnotherVariable()
{
    int t = ThreadIndex.X;
    int[] d = data;
    int u = 0;
    var __gsharp_arg_temp_0 = u = t;
    {
        var __gsharp_arg_temp_1 = d[__gsharp_arg_temp_0];
    }

    SetAfterBarrier(ref d[__gsharp_arg_temp_0], 5);
}

    // => p.AddGet(c ? SuspendValue(SetXAndReturn(ref alias, 500)) : 0) -> written by the IR
    public void InReceiverOfASplitArgument()
{
    var __gsharp_arg_temp_0 = p;
    var __gsharp_cond_temp_0 = default;
    if (c)
    {
        var __gsharp_arg_temp_1 = SetXAndReturn(ref alias, 500);
        var __gsharp_call_temp_2 = SuspendValue(__gsharp_arg_temp_1);
        __gsharp_cond_temp_0 = __gsharp_call_temp_2;
    }
    else
    {
        __gsharp_cond_temp_0 = 0;
    }

    return __gsharp_arg_temp_0.AddGet(__gsharp_cond_temp_0);
}

    // => p.AddGet(c ? SuspendValue(SetXAndReturn(ref p, 500)) : 0) -> written by the IR
    public void RefReceiverOfASplitArgument()
{
    var __gsharp_cond_temp_0 = default;
    if (c)
    {
        var __gsharp_arg_temp_0 = SetXAndReturn(ref p, 500);
        var __gsharp_call_temp_1 = SuspendValue(__gsharp_arg_temp_0);
        __gsharp_cond_temp_0 = __gsharp_call_temp_1;
    }
    else
    {
        __gsharp_cond_temp_0 = 0;
    }

    return p.AddGet(__gsharp_cond_temp_0);
}

    // => p.ReadGet(c ? SuspendValue(SetXAndReturn(ref alias, 500)) : 0) -> written by the IR
    public void ReadonlyMethodOnInReceiver()
{
    var __gsharp_cond_temp_0 = default;
    if (c)
    {
        var __gsharp_arg_temp_0 = SetXAndReturn(ref alias, 500);
        var __gsharp_call_temp_1 = SuspendValue(__gsharp_arg_temp_0);
        __gsharp_cond_temp_0 = __gsharp_call_temp_1;
    }
    else
    {
        __gsharp_cond_temp_0 = 0;
    }

    return p.ReadGet(__gsharp_cond_temp_0);
}

    // => p.AddGet(SuspendValue(SetXAndReturn(ref alias, 500))) -> written by the IR
    public void InReceiverOfASplitCall()
{
    var __gsharp_arg_temp_0 = p;
    var __gsharp_arg_temp_1 = SetXAndReturn(ref alias, 500);
    var __gsharp_call_temp_2 = SuspendValue(__gsharp_arg_temp_1);
    return __gsharp_arg_temp_0.AddGet(__gsharp_call_temp_2);
}

    // => p.AddGet(data[0] + SuspendValue(SetXAndReturn(ref alias, 500))) -> written by the IR
    public void InReceiverWithEarlierArgument()
{
    var __gsharp_arg_temp_0 = p;
    var __gsharp_arg_temp_1 = data[0];
    var __gsharp_arg_temp_2 = SetXAndReturn(ref alias, 500);
    var __gsharp_call_temp_3 = SuspendValue(__gsharp_arg_temp_2);
    return __gsharp_arg_temp_0.AddGet(__gsharp_arg_temp_1 + __gsharp_call_temp_3);
}

    // => h.Inner.AddGet(SuspendValue(SetXAndReturn(ref alias, 500))) -> written by the IR
    public void ReadonlyFieldReceiver()
{
    var __gsharp_arg_temp_0 = h.Inner;
    var __gsharp_arg_temp_1 = SetXAndReturn(ref alias, 500);
    var __gsharp_call_temp_2 = SuspendValue(__gsharp_arg_temp_1);
    return __gsharp_arg_temp_0.AddGet(__gsharp_call_temp_2);
}

    // => p.SuspendingAdd(SuspendValue(SetXAndReturn(ref alias, 500))) -> written by the IR
    public void InReceiverOfASuspendingMethod()
{
    var __gsharp_arg_temp_0 = p;
    var __gsharp_arg_temp_1 = SetXAndReturn(ref alias, 500);
    var __gsharp_call_temp_2 = SuspendValue(__gsharp_arg_temp_1);
    var __gsharp_call_temp_3 = __gsharp_arg_temp_0.SuspendingAdd(__gsharp_call_temp_2);
    return __gsharp_call_temp_3;
}

    // => p.SuspendingAdd(SetXAndReturn(ref alias, 500)) -> written by the IR
    public void InReceiverOfASuspendingMethodWithAPlainArgument()
{
    var __gsharp_arg_temp_0 = p;
    var __gsharp_arg_temp_1 = SetXAndReturn(ref alias, 500);
    var __gsharp_call_temp_2 = __gsharp_arg_temp_0.SuspendingAdd(__gsharp_arg_temp_1);
    return __gsharp_call_temp_2;
}

    // => p.SuspendingCombine(ref alias) -> written by the IR
    public void InReceiverOfASuspendingMethodWithARefArgument()
{
    var __gsharp_arg_temp_0 = p;
    var __gsharp_call_temp_1 = __gsharp_arg_temp_0.SuspendingCombine(ref alias);
    return __gsharp_call_temp_1;
}

    // => p[SuspendValue(SetXAndReturn(ref alias, 500))] -> fallback ReadOnlyVariableReceiver
    public void InReceiverOfAnIndexer()
{
    var __gsharp_arg_temp_0 = SetXAndReturn(ref alias, 500);
    var __gsharp_call_temp_1 = SuspendValue(__gsharp_arg_temp_0);
    return p[__gsharp_call_temp_1];
}

    // => p.AddGet(Suspend()) + p.ReadGet(SuspendValue(SetXAndReturn(ref alias, 500))) -> written by the IR
    public void TwoCallsOnTheSameInReceiver()
{
    var __gsharp_arg_temp_0 = p;
    var __gsharp_call_temp_1 = Suspend();
    var __gsharp_arg_temp_2 = __gsharp_arg_temp_0.AddGet(__gsharp_call_temp_1);
    var __gsharp_arg_temp_3 = SetXAndReturn(ref alias, 500);
    var __gsharp_call_temp_4 = SuspendValue(__gsharp_arg_temp_3);
    return __gsharp_arg_temp_2 + p.ReadGet(__gsharp_call_temp_4);
}

    // => Pair(p.AddGet(Suspend()), p.AddGet(SuspendValue(SetXAndReturn(ref alias, 500)))) -> written by the IR
    public void TwoCopiedCallsOnTheSameInReceiver()
{
    var __gsharp_arg_temp_0 = p;
    var __gsharp_call_temp_1 = Suspend();
    var __gsharp_arg_temp_2 = __gsharp_arg_temp_0.AddGet(__gsharp_call_temp_1);
    var __gsharp_arg_temp_3 = p;
    var __gsharp_arg_temp_4 = SetXAndReturn(ref alias, 500);
    var __gsharp_call_temp_5 = SuspendValue(__gsharp_arg_temp_4);
    return Pair(__gsharp_arg_temp_2, __gsharp_arg_temp_3.AddGet(__gsharp_call_temp_5));
}

    // WriteOutThenRead(out int x, x = 7, x, SuspendValue(0), result); -> written by the IR
    public void OutDeclarationReadByLaterArguments()
{
    int x;
    var __gsharp_arg_temp_0 = x = 7;
    var __gsharp_arg_temp_1 = x;
    var __gsharp_call_temp_2 = SuspendValue(0);
    WriteOutThenRead(out x, __gsharp_arg_temp_0, __gsharp_arg_temp_1, __gsharp_call_temp_2, result);
}

    // result[0] = c ? SuspendWithOut(out int y) + y : 0; -> written by the IR
    public void OutDeclarationInAConditionalArgument()
{
    int y;
    var __gsharp_cond_temp_0 = default;
    if (c)
    {
        var __gsharp_call_temp_0 = SuspendWithOut(out y);
        __gsharp_cond_temp_0 = __gsharp_call_temp_0 + y;
    }
    else
    {
        __gsharp_cond_temp_0 = 0;
    }

    result[0] = __gsharp_cond_temp_0;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void SuspendWithOut()
{
    Gpu.SyncThreads();
    y = 5;
    return 1;
}

    // result[l] = Pair(data[l], SuspendWithOut(out int z) + z); -> written by the IR
    public void OutDeclarationAfterEarlierArgument()
{
    int l = ThreadIndex.X;
    int z;
    var __gsharp_arg_temp_0 = data[l];
    var __gsharp_call_temp_1 = SuspendWithOut(out z);
    result[l] = Pair(__gsharp_arg_temp_0, __gsharp_call_temp_1 + z);
}

    // => Pair(data[0], SuspendWithOut(out int z) + z) -> written by the IR
    public void OutDeclarationInAnExpressionBody()
{
    int z;
    var __gsharp_arg_temp_0 = data[0];
    var __gsharp_call_temp_1 = SuspendWithOut(out z);
    return Pair(__gsharp_arg_temp_0, __gsharp_call_temp_1 + z);
}

    // data[0] = Pair(data[0], SuspendWithOut(out int z) + z); -> written by the IR
    public void OutDeclarationInABranchWithoutBraces()
{
    if (c)
    {
        int z;
        var __gsharp_arg_temp_0 = data[0];
        var __gsharp_call_temp_1 = SuspendWithOut(out z);
        data[0] = Pair(__gsharp_arg_temp_0, __gsharp_call_temp_1 + z);
    }
}

    // data[0] = Pair(data[0], SuspendWithOut(out int z) + z); -> written by the IR
    public void OutDeclarationInABranchBesideALocalOfTheName()
{
    if (c)
    {
        int z;
        var __gsharp_arg_temp_0 = data[0];
        var __gsharp_call_temp_1 = SuspendWithOut(out z);
        data[0] = Pair(__gsharp_arg_temp_0, __gsharp_call_temp_1 + z);
    }
    else
    {
        int z = 3;
        data[0] = z;
    }
}

    // data[l] = Pair(data[l], SuspendWithOut(out int y) + y); -> written by the IR
    public void OutDeclarationNameShadowedByALambdaLocal()
{
    int l = ThreadIndex.X;
    Func<int, int> twice = v =>
    {
        int y = v * 2;
        return y;
    };
    int y;
    var __gsharp_arg_temp_0 = data[l];
    var __gsharp_call_temp_1 = SuspendWithOut(out y);
    data[l] = Pair(__gsharp_arg_temp_0, __gsharp_call_temp_1 + y);
    data[l] += twice(1);
}
}
