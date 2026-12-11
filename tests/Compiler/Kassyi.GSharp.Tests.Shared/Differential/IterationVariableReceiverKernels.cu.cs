#nullable enable
#pragma warning disable CS8656
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A non-readonly struct whose method and getter change <see cref="X"/> (the receiver is the variable itself).</summary>
public partial struct IterVarCounter
{
    public int X;

    public IterVarCounter(int x)
    {
        X = x;
    }

    [GpuDeviceFunction]
    public int AddGet(int v)
    {
        X += v;
        return X;
    }

    public int Next => AddGet(1);
}

/// <summary>A disposable struct resource for <see langword="using"/> variables.</summary>
public struct IterVarResource : IDisposable
{
    public int X;

    public IterVarResource(int x)
    {
        X = x;
    }

    [GpuDeviceFunction]
    public int AddGet(int v)
    {
        X += v;
        return X;
    }

    public void Dispose()
    {
    }
}

/// <summary>
/// Kernels that call a mutating struct method or getter on a <see langword="foreach"/>, <see langword="using"/> or
/// pattern variable. C# passes the variable itself as the receiver (no defensive copy); only <see langword="in"/>,
/// <see langword="ref readonly"/> and <see langword="readonly"/> variables are copied. Every kernel writes
/// <c>r[2 * t]</c> and <c>r[2 * t + 1]</c>.
/// </summary>
[SkipSnapshotConsistency("Value tests only: the receiver rule is checked by running the kernels, not by a snapshot")]
public static partial class IterationVariableReceiverKernels
{
    [GpuKernel]
    public static void ForeachMethodKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += c.AddGet(5);
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void ForeachGetterKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += c.Next;
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    // The barrier makes the CPU paths lower the foreach to an indexed loop with an ordinary local.
    [GpuKernel]
    public static void ForeachAcrossBarrierKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int sum = 0;
        int ret = 0;
        foreach (var c in items)
        {
            ret += c.AddGet(5);
            Gpu.SyncThreads();
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void UsingVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        using var d = new IterVarResource(3);
        int ret = d.AddGet(5);
        r[t * 2] = d.X;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void UsingStatementKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        int ret;
        int x;
        using (var d = new IterVarResource(3))
        {
            ret = d.AddGet(5);
            x = d.X;
        }
        r[t * 2] = x;
        r[t * 2 + 1] = ret;
    }

    [GpuKernel]
    public static void PatternVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var source = new IterVarCounter(3);
        int ret = 0;
        int x = 0;
        if (source is IterVarCounter p)
        {
            ret = p.AddGet(5);
            x = p.X;
        }
        r[t * 2] = x;
        r[t * 2 + 1] = ret;
    }

    // A foreach variable over a span is a copy of the element: the call changes the copy, not the span.
    [GpuKernel]
    public static void ForeachSpanVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var seg = items.AsSpan(t * 3, 3);
        int sum = 0;
        foreach (var c in seg)
        {
            c.AddGet(5);
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = seg[0].X;
    }

    [GpuKernel]
    public static void ForeachRefVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var seg = items.AsSpan(t * 3, 3);
        int sum = 0;
        foreach (ref var c in seg)
        {
            c.AddGet(5);
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = seg[0].X;
    }

    // A ref readonly foreach variable is a readonly variable: C# calls the method on a copy.
    [GpuKernel]
    public static void ForeachRefReadonlyVariableKernel(int[] data, IterVarCounter[] items, int[] r)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= data.Length) { return; }
        var seg = items.AsSpan(t * 3, 3);
        int sum = 0;
        int ret = 0;
        foreach (ref readonly var c in seg)
        {
            ret += c.AddGet(5);
            sum += c.X;
        }
        r[t * 2] = sum;
        r[t * 2 + 1] = ret;
    }
}
