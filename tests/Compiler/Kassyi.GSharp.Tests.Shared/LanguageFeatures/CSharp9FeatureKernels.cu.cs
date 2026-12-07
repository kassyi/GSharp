#nullable enable
using Kassyi.GSharp.Core;
using System.Runtime.CompilerServices;
using System;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

// C# 9 lambda discard parameters ((_, _) => ...)
public static partial class LambdaDiscardParametersKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        Func<int, int, int> f = (_, _) => 7;
        Func<int, int, int> g = (_, b) => b + v;
        Func<int, int, int, int> h = (_, b, _) => b * 2;
        return f(v, 1) + g(0, 5) + h(1, v, 3);
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        Func<int, int, int> f = (_, _) => 7;
        Func<int, int, int> g = (_, b) => b + v;
        Func<int, int, int, int> h = (_, b, _) => b * 2;
        o[t] = f(v, 1) + g(0, 5) + h(1, v, 3);
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 9 attributes on local functions, their parameters and return value
[AttributeUsage(AttributeTargets.All)]
public sealed class TestMarkerAttribute : Attribute
{
}

public static partial class LocalFunctionAttributesKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Inc(int x) => x + 1;

        [Obsolete("kept for the test")]
        static int Dec(int x) => x - 1;

        [return: TestMarker]
        static int Id([TestMarker] int x) => x;

#pragma warning disable CS0618
        return Inc(v) + Dec(v) * 3 + Id(v) * 5;
#pragma warning restore CS0618
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Inc(int x) => x + 1;

        [Obsolete("kept for the test")]
        static int Dec(int x) => x - 1;

        [return: TestMarker]
        static int Id([TestMarker] int x) => x;

#pragma warning disable CS0618
        o[t] = Inc(v) + Dec(v) * 3 + Id(v) * 5;
#pragma warning restore CS0618
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 9 target-typed new() as a local initializer, with arguments, initializer, nullable
public struct TnPair
{
    public int A;
    public int B;

    public TnPair(int a, int b)
    {
        A = a;
        B = b;
    }
}

public static partial class TargetTypedNewLocalKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        TnPair p = new(v, 2);
        TnPair q = new() { A = v, B = 5 };
        TnPair z = new();
        TnPair? n = new(3, v);
        int r = p.A + p.B * 3 + q.A * 5 + q.B * 7 + z.A * 11 + z.B * 13 + n.Value.B * 17;
        return r;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        TnPair p = new(v, 2);
        TnPair q = new() { A = v, B = 5 };
        TnPair z = new();
        TnPair? n = new(3, v);
        o[t] = p.A + p.B * 3 + q.A * 5 + q.B * 7 + z.A * 11 + z.B * 13 + n.Value.B * 17;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }

    [GpuKernel]
    public static void BarrierKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        TnPair p = new(v, 2);
        TnPair z = new();
        Gpu.SyncThreads();
        o[t] = p.A + p.B * 3 + z.A * 11 + z.B * 13;
    }

    public static int DevBarrier(int v)
    {
        TnPair p = new(v, 2);
        TnPair z = new();
        return p.A + p.B * 3 + z.A * 11 + z.B * 13;
    }
}

// C# 9 target-typed new() as argument, return value, array element, conditional branch, field initializer
public struct TcPair
{
    public int A;
    public int B;

    public TcPair(int a, int b)
    {
        A = a;
        B = b;
    }
}

public struct TcHolder
{
    public TcPair P;
    public TcPair Q;
}

public static partial class TargetTypedNewContextsKernels
{
    [GpuDeviceFunction]
    public static int Sum(TcPair p) => p.A * 3 + p.B;

    [GpuDeviceFunction]
    public static TcPair Make(int v) => new(v, 4);

    [GpuDeviceFunction]
    public static int DevArgument(int v) => Sum(new(v, 2));

    [GpuDeviceFunction]
    public static int DevReturn(int v)
    {
        TcPair p = Make(v);
        return p.A + p.B * 5;
    }

    [GpuDeviceFunction]
    public static int DevArray(int v)
    {
        TcPair[] a = { new(v, 1), new(2, 2) };
        TcPair[] b = new TcPair[2] { new(3, v), new() };
        return a[0].A + a[1].B * 3 + b[0].B * 5 + b[1].A * 7;
    }

    [GpuDeviceFunction]
    public static int DevConditional(int v)
    {
        TcPair p = (v & 1) == 0 ? new(v, 1) : new(1, v);
        return p.A * 3 + p.B;
    }

    [GpuDeviceFunction]
    public static int DevFieldInit(int v)
    {
        TcHolder h = new() { P = new(v, 1), Q = new() };
        h.Q = new(2, v);
        return h.P.A + h.P.B * 3 + h.Q.A * 5 + h.Q.B * 7;
    }

    [GpuKernel]
    public static void ArgumentKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevArgument(i[t]);
    }

    [GpuKernel]
    public static void ReturnKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevReturn(i[t]);
    }

    [GpuKernel]
    public static void ArrayKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevArray(i[t]);
    }

    [GpuKernel]
    public static void ConditionalKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevConditional(i[t]);
    }

    [GpuKernel]
    public static void FieldInitKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevFieldInit(i[t]);
    }
}

// C# 9 target-typed conditional (c ? v : null to int?, c ? null : 1 to long?, struct vs null)
public struct TcPoint
{
    public int A;
    public int B;
}

public static partial class TargetTypedConditionalKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        bool c = (v & 1) == 0;
        int? n = c ? v : null;
        long? l = c ? null : 1;
        TcPoint? p = c ? null : new TcPoint { A = v, B = 2 };
        return (n ?? -1) + (int)(l ?? 100) * 3 + (p?.A ?? 55) * 5;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        bool c = (v & 1) == 0;
        int? n = c ? v : null;
        long? l = c ? null : 1;
        TcPoint? p = c ? null : new TcPoint { A = v, B = 2 };
        o[t] = (n ?? -1) + (int)(l ?? 100) * 3 + (p?.A ?? 55) * 5;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }

    [GpuKernel]
    public static void BarrierKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        bool c = (v & 1) == 0;
        int? n = c ? v : null;
        TcPoint? p = c ? null : new TcPoint { A = v, B = 2 };
        Gpu.SyncThreads();
        o[t] = (n ?? -1) + (p?.A ?? 55) * 5;
    }

    public static int DevBarrier(int v)
    {
        bool c = (v & 1) == 0;
        int? n = c ? v : null;
        TcPoint? p = c ? null : new TcPoint { A = v, B = 2 };
        return (n ?? -1) + (p?.A ?? 55) * 5;
    }
}

// C# 9 extended partial methods (accessibility, non-void return) as a device function and a kernel
public static partial class ExtendedPartialMethodsKernels
{
    // Attribute on the defining declaration
    [GpuDeviceFunction]
    public static partial int TwiceDefining(int v);

    // Attribute on the implementing declaration
    public static partial int TwiceImplementing(int v);

    [GpuDeviceFunction]
    public static int Dev(int v) => TwiceDefining(v) + TwiceImplementing(v) * 3;

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }

    [GpuKernel]
    public static partial void PartialKernel(int[] i, int[] o);
}

public static partial class ExtendedPartialMethodsKernels
{
    public static partial int TwiceDefining(int v) => v * 2;

    [GpuDeviceFunction]
    public static partial int TwiceImplementing(int v) => v * 2 + 1;

    public static partial void PartialKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 9 init accessors (auto and with a body) on a struct, object initializer, constructor assignment
public struct InitPoint
{
    public int A { get; init; }

    public int B { get; init; }

    private int _c;

    public int C
    {
        get => _c;
        init => _c = value * 2;
    }

    public InitPoint(int a)
    {
        A = a;
        B = 9;
        _c = 0;
    }
}

public static partial class InitOnlySettersKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        InitPoint p = new InitPoint { A = v, B = 2, C = 3 };
        InitPoint q = new InitPoint(v) { C = v };
        return p.A + p.B * 3 + p.C * 5 + q.A * 7 + q.B * 11 + q.C * 13;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        InitPoint p = new InitPoint { A = v, B = 2, C = 3 };
        InitPoint q = new InitPoint(v) { C = v };
        o[t] = p.A + p.B * 3 + p.C * 5 + q.A * 7 + q.B * 11 + q.C * 13;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }

    [GpuKernel]
    public static void BarrierKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        InitPoint p = new InitPoint { A = v, B = 2, C = 3 };
        Gpu.SyncThreads();
        o[t] = p.A + p.B * 3 + p.C * 5;
    }

    public static int DevBarrier(int v)
    {
        InitPoint p = new InitPoint { A = v, B = 2, C = 3 };
        return p.A + p.B * 3 + p.C * 5;
    }
}

// C# 9 static anonymous functions (static lambda, static anonymous method)
public static partial class StaticLambdasKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        Func<int, int> f = static x => x * 2 + 1;
        Func<int, int, int> g = static (a, b) => a - b;
        Func<int, int> h = static delegate (int x) { return x ^ 5; };
        return f(v) + g(v, 3) * 3 + h(v) * 5;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        Func<int, int> f = static x => x * 2 + 1;
        Func<int, int, int> g = static (a, b) => a - b;
        Func<int, int> h = static delegate (int x) { return x ^ 5; };
        o[t] = f(v) + g(v, 3) * 3 + h(v) * 5;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }

    [GpuKernel]
    public static void BarrierKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        Func<int, int> f = static x => x * 2 + 1;
        Gpu.SyncThreads();
        o[t] = f(v);
    }

    public static int DevBarrier(int v) => v * 2 + 1;
}

// sizeof of built-in types inside a constant expression (a sizeof that is the whole expression is reported)
public static partial class SizeofInExpressionKernels
{
    [GpuDeviceFunction]
    public static unsafe int Dev(int v) => v + (sizeof(int) * 10 + sizeof(long) * 2);

    [GpuKernel]
    public static unsafe void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = i[t] + (sizeof(int) * 10 + sizeof(long) * 2);
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}
