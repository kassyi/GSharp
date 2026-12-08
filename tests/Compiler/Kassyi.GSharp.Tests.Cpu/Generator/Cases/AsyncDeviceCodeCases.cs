#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases
{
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

    [AsyncMethodBuilder(typeof(StartedTaskBuilder))]
    public struct StartedTask { public int Started; }

    // Create() gives 10, Start adds 1 and runs the body, SetResult adds 100: C# gives Started == 111 for an async method
    public struct StartedTaskBuilder
    {
        private int _s;
        public StartedTask Task => new StartedTask { Started = _s };
        public static StartedTaskBuilder Create() => new StartedTaskBuilder { _s = 10 };
        public void Start<T>(ref T sm) where T : IAsyncStateMachine { _s += 1; sm.MoveNext(); }
        public void SetStateMachine(IAsyncStateMachine sm) { }
        public void SetResult() { _s += 100; }
        public void SetException(Exception e) { }
        public void AwaitOnCompleted<TA, TSM>(ref TA a, ref TSM s) where TA : INotifyCompletion where TSM : IAsyncStateMachine { }
        public void AwaitUnsafeOnCompleted<TA, TSM>(ref TA a, ref TSM s) where TA : ICriticalNotifyCompletion where TSM : IAsyncStateMachine { }
    }

    [AsyncMethodBuilder(typeof(ValTaskBuilder<>))]
    public struct ValTask<T> { public T Value; }

    public struct ValTaskBuilder<T>
    {
        private T _value;
        public ValTask<T> Task => new ValTask<T> { Value = _value };
        public static ValTaskBuilder<T> Create() => default;
        public void Start<TSM>(ref TSM sm) where TSM : IAsyncStateMachine => sm.MoveNext();
        public void SetStateMachine(IAsyncStateMachine sm) { }
        public void SetResult(T result) { _value = result; }
        public void SetException(Exception e) { }
        public void AwaitOnCompleted<TA, TSM>(ref TA a, ref TSM s) where TA : INotifyCompletion where TSM : IAsyncStateMachine { }
        public void AwaitUnsafeOnCompleted<TA, TSM>(ref TA a, ref TSM s) where TA : ICriticalNotifyCompletion where TSM : IAsyncStateMachine { }
    }

    public struct ReadyAwaiter : INotifyCompletion
    {
        public bool IsCompleted => true;
        public int GetResult() => 7;
        public void OnCompleted(Action continuation) { }
    }

    public struct ReadyAwaitable { public ReadyAwaiter GetAwaiter() => default; }

    public struct MacroVector
    {
        public int X;
        public MacroVector(int x) { X = x; }

        [GpuOperatorMacro(typeof(MacroVectorOps), nameof(MacroVectorOps.Add))]
        public static MacroVector operator +(MacroVector l, MacroVector r) => throw new GpuOnlyException();
    }

    public static partial class MacroVectorOps
    {
        [GpuDeviceFunction]
        public static void Add(ref MacroVector result, MacroVector l, MacroVector r) { result.X = l.X + r.X; }
    }

    // Every form in which a kernel or device function is, or holds, an async function. Each device function has its own
    // kernel that calls it; names tell the form.
    public static partial class AsyncDeviceCodeCases
    {
        [GpuDeviceFunction]
        [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
        public static async EmptyTask EmptyBuilderFunction(int t) { }

        [GpuKernel]
        public static void EmptyBuilderKernel(int[] o) { int t = ThreadIndex.X; EmptyBuilderFunction(t); o[t] = t; }

        [GpuDeviceFunction]
        public static async StartedTask StartedFunction(int t) { }

        [GpuKernel]
        public static void StartedKernel(int[] o) { int t = ThreadIndex.X; o[t] = StartedFunction(t).Started; }

        [GpuDeviceFunction]
        public static async ValTask<int> ValueFunction(int t) { return t + 1; }

        [GpuKernel]
        public static void ValueKernel(int[] o) { int t = ThreadIndex.X; o[t] = ValueFunction(t).Value; }

        [GpuDeviceFunction]
        public static async ValTask<int> ValueActiveMaskFunction(int t) { Warp.ActiveMask(); return t + 1; }

        [GpuKernel]
        public static void ValueActiveMaskKernel(int[] o) { int t = ThreadIndex.X; o[t] = ValueActiveMaskFunction(t).Value; }

        [GpuDeviceFunction]
        [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
        public static async EmptyTask ActiveMaskFunction(int t) { Warp.ActiveMask(); }

        [GpuKernel]
        public static void ActiveMaskKernel(int[] o) { int t = ThreadIndex.X; ActiveMaskFunction(t); o[t] = t; }

        [GpuDeviceFunction]
        [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
        public static async EmptyTask BarrierFunction(int t) { Gpu.SyncThreads(); }

        [GpuKernel]
        public static void BarrierKernel(int[] o) { int t = ThreadIndex.X; BarrierFunction(t); o[t] = t; }

        [GpuDeviceFunction]
        public static async ValueTask ValueTaskFunction(int t) { Warp.ActiveMask(); }

        [GpuKernel]
        public static void ValueTaskKernel(int[] o) { int t = ThreadIndex.X; ValueTaskFunction(t); o[t] = t; }

        [GpuDeviceFunction]
        public static async void AsyncVoidActiveMaskFunction(int t) { Warp.ActiveMask(); }

        [GpuKernel]
        public static void AsyncVoidActiveMaskKernel(int[] o) { int t = ThreadIndex.X; AsyncVoidActiveMaskFunction(t); o[t] = t; }

        [GpuDeviceFunction]
        public static async void AsyncVoidFunction(int t) { }

        [GpuKernel]
        public static void AsyncVoidKernel(int[] o) { int t = ThreadIndex.X; AsyncVoidFunction(t); o[t] = t; }

        [GpuKernel]
        public static void LocalFunctionKernel(int[] o)
        {
            int t = ThreadIndex.X;
            [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
            async EmptyTask Local(int x) { o[x] = x; }
            Local(t);
            Gpu.SyncThreads();
            o[t] += 1;
        }

        [GpuKernel]
        public static void LambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var f = async ValTask<int> (int x) => x + 1;
            o[t] = f(t).Value;
            Gpu.SyncThreads();
        }

        [GpuKernel]
        [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
        public static async EmptyTask AsyncKernel(int[] o) { o[ThreadIndex.X] = 1; }

        [GpuDeviceFunction]
        [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
        public static async EmptyTask MacroFunction(int t)
        {
            MacroVector a = new MacroVector(1), b = new MacroVector(2);
            MacroVector c = default;
            c = a + b;
        }

        [GpuKernel]
        public static void MacroKernel(int[] o) { int t = ThreadIndex.X; MacroFunction(t); o[t] = t; }

        [GpuDeviceFunction]
        public static partial ValTask<int> PartialSuspendingFunction(int t);

        public static async partial ValTask<int> PartialSuspendingFunction(int t) { Warp.ActiveMask(); return t + 1; }

        [GpuKernel]
        public static void PartialSuspendingKernel(int[] o) { int t = ThreadIndex.X; o[t] = PartialSuspendingFunction(t).Value; }

        [GpuDeviceFunction]
        public static partial ValTask<int> PartialPlainFunction(int t);

        public static async partial ValTask<int> PartialPlainFunction(int t) { return t + 1; }

        [GpuKernel]
        public static void PartialPlainKernel(int[] o) { int t = ThreadIndex.X; o[t] = PartialPlainFunction(t).Value; }

        [GpuDeviceFunction]
        [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
        public static async EmptyTask GridSyncFunction(int t) { Gpu.SyncGrid(); }

        [GpuKernel]
        public static void GridSyncKernel(int[] o) { int t = ThreadIndex.X; GridSyncFunction(t); o[t] = t; }

        [GpuDeviceFunction]
        public static async ValTask<int> AwaitFunction(int t) { int x = await new ReadyAwaitable(); return t + x; }

        [GpuKernel]
        public static void AwaitKernel(int[] o) { int t = ThreadIndex.X; o[t] = AwaitFunction(t).Value; }

#pragma warning disable GSH0046
        [GpuDeviceFunction]
        [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
        public static async EmptyTask PragmaSuspendingFunction(int t) { Warp.ActiveMask(); }

        [GpuDeviceFunction]
        [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
        public static async EmptyTask PragmaPlainFunction(int t) { }
#pragma warning restore GSH0046

        [GpuKernel]
        public static void PragmaKernel(int[] o) { int t = ThreadIndex.X; PragmaSuspendingFunction(t); PragmaPlainFunction(t); o[t] = t; }

        // What is not device code is not left out
        public static async Task<int> HostAsync(int x)
        {
            var f = async (int y) => y + 1;
            return await f(x);
        }

        [GpuDeviceFunction]
        public static int PlainFunction(int t) => t + 1;

        [GpuKernel]
        public static void PlainKernel(int[] o) { int t = ThreadIndex.X; o[t] = PlainFunction(t); }

        [GpuDeviceFunction]
        public static partial StartedTask PartialMacroFunction(int t);

        public static async partial StartedTask PartialMacroFunction(int t)
        {
            MacroVector a = new MacroVector(1), b = new MacroVector(2);
            MacroVector c = default;
            c = a + b;
        }

        [GpuKernel]
        public static void PartialMacroKernel(int[] o) { int t = ThreadIndex.X; o[t] = PartialMacroFunction(t).Started; }

        // A function that suspends and awaits: one GSH0046, at its name
        [GpuDeviceFunction]
        public static async ValTask<int> AwaitSuspendingFunction(int t) { Warp.ActiveMask(); int x = await new ReadyAwaitable(); return t + x; }

        [GpuKernel]
        public static void AwaitSuspendingKernel(int[] o) { int t = ThreadIndex.X; o[t] = AwaitSuspendingFunction(t).Value; }

        // What the transpiler finds in the body of an async function is reported besides GSH0046: GSH0003 at the await using
        [GpuDeviceFunction]
        public static async ValTask<int> AwaitUsingFunction(int t)
        {
            await using var r = new DisposableResource { V = t };
            return r.V;
        }

        [GpuKernel]
        public static void AwaitUsingKernel(int[] o) { int t = ThreadIndex.X; o[t] = AwaitUsingFunction(t).Value; }
    }

    public struct DisposableResource : IAsyncDisposable
    {
        public int V;
        public ValueTask DisposeAsync() => default;
    }
}
