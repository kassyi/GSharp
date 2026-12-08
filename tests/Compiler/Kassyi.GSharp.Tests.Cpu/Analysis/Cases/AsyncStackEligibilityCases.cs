using System;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace AsyncStackEligibilityCases;

public struct EmptyTask;

public struct EmptyTaskBuilder
{
    public EmptyTask Task => default;
    public static EmptyTaskBuilder Create() => default;
    public void Start<T>(ref T sm) where T : IAsyncStateMachine => sm.MoveNext();
    public void SetStateMachine(IAsyncStateMachine sm) { }
    public void SetResult() { }
    public void SetException(Exception e) { }
    public void AwaitOnCompleted<TA, TSM>(ref TA a, ref TSM s) where TA : INotifyCompletion where TSM : IAsyncStateMachine { }
    public void AwaitUnsafeOnCompleted<TA, TSM>(ref TA a, ref TSM s) where TA : ICriticalNotifyCompletion where TSM : IAsyncStateMachine { }
}

// Kernels and device functions that reach a barrier, async or not. A barrier would let a stack form be built, so the
// reason of each row is the async form itself.
public static partial class Cases
{
    [GpuDeviceFunction]
    [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
    public static async EmptyTask AsyncBarrierFunction(int t) { Gpu.SyncThreads(); }

    [GpuKernel]
    public static void CallsAsyncBarrierKernel(int[] o) { int t = ThreadIndex.X; AsyncBarrierFunction(t); o[t] = t; }

    [GpuKernel]
    [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
    public static async EmptyTask AsyncBarrierKernel(int[] o) { Gpu.SyncThreads(); o[ThreadIndex.X] = 1; }

    [GpuKernel]
    public static void LocalAsyncKernel(int[] o)
    {
        int t = ThreadIndex.X;
        [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
        async EmptyTask Local(int x) { o[x] = x; }
        Local(t);
        Gpu.SyncThreads();
    }

    // Async and a grid sync: the async reason comes first
    [GpuDeviceFunction]
    [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
    public static async EmptyTask AsyncGridSyncFunction(int t) { Gpu.SyncGrid(); }

    [GpuKernel]
    public static void CallsAsyncGridSyncKernel(int[] o) { int t = ThreadIndex.X; AsyncGridSyncFunction(t); o[t] = t; }

    [GpuDeviceFunction]
    public static int PlainBarrierFunction(int t) { Gpu.SyncThreads(); return t; }

    [GpuKernel]
    public static void CallsPlainBarrierKernel(int[] o) { int t = ThreadIndex.X; o[t] = PlainBarrierFunction(t); }
}
