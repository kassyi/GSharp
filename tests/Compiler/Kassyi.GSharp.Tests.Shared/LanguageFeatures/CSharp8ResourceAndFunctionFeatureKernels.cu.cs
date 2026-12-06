#nullable enable
using Kassyi.GSharp.Core;
using System;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

// C# 8 using declaration (using var) on an IDisposable struct: order, early return, barrier
public struct UdRes : IDisposable
{
    public int[] O;
    public int T;
    public int Id;

    public void Dispose()
    {
        O[T] = O[T] * 10 + Id;
    }
}

public static partial class UsingDeclarationKernels
{
    [GpuDeviceFunction]
    public static void Work(int[] o, int t, int v)
    {
        o[t] = 0;
        using var a = new UdRes { O = o, T = t, Id = 1 };
        using var b = new UdRes { O = o, T = t, Id = 2 };
        if (v < 0)
        {
            return;
        }

        o[t] += 100;
    }

    public static int Dev(int v)
    {
        int[] o = new int[1];
        Work(o, 0, v);
        return o[0];
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        o[t] = 0;
        using var a = new UdRes { O = o, T = t, Id = 1 };
        using var b = new UdRes { O = o, T = t, Id = 2 };
        if (v < 0)
        {
            return;
        }

        o[t] += 100;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        Work(o, t, i[t]);
    }
}

// C# 8 disposable ref struct (pattern-based Dispose) with using var and using statement
public ref struct RefRes
{
    public int[] O;
    public int T;
    public int Id;

    public void Dispose()
    {
        O[T] = O[T] * 10 + Id;
    }
}

public static partial class UsingDeclarationRefStructKernels
{
    [GpuDeviceFunction]
    public static void Work(int[] o, int t, int v)
    {
        o[t] = 0;
        using var a = new RefRes { O = o, T = t, Id = 1 };
        using (var b = new RefRes { O = o, T = t, Id = 2 })
        {
            o[t] += v & 7;
        }

        o[t] += 100;
    }

    public static int Dev(int v)
    {
        int[] o = new int[1];
        Work(o, 0, v);
        return o[0];
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        Work(o, t, i[t]);
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        o[t] = 0;
        using var a = new RefRes { O = o, T = t, Id = 1 };
        using (var b = new RefRes { O = o, T = t, Id = 2 })
        {
            o[t] += v & 7;
        }

        o[t] += 100;
    }
}

// C# 8 static local functions (value, ref parameter, expression body, call after a barrier)
public static partial class StaticLocalFunctionKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        int k = v & 3;
        static int Mul(int a, int b) => a * b;
        static void Bump(ref int x, int by)
        {
            x += by;
        }

        int r = Mul(v, 3) + k;
        Bump(ref r, Mul(k, 5));
        return r;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        int k = v & 3;
        static int Mul(int a, int b) => a * b;
        static void Bump(ref int x, int by)
        {
            x += by;
        }

        int r = Mul(v, 3) + k;
        Bump(ref r, Mul(k, 5));
        o[t] = r;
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
        int k = v & 3;
        static int Mul(int a, int b) => a * b;
        int r = Mul(v, 3) + k;
        Gpu.SyncThreads();
        static void Bump(ref int x, int by)
        {
            x += by;
        }

        Bump(ref r, Mul(k, 5));
        o[t] = r;
    }
}

// C# 8 name shadowing in nested functions (a lambda or local function parameter hides an outer local)
public static partial class NameShadowingNestedFunctionsKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        int x = v;
        int k = 3;
        int Local(int x) => x * 2 + k;
        Func<int, int> lam = x => x - 1;
        Func<int, int> lam2 = (int k) => k + 100;
        return Local(5) + lam(10) + lam2(1) + x;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        int x = v;
        int k = 3;
        int Local(int x) => x * 2 + k;
        Func<int, int> lam = x => x - 1;
        Func<int, int> lam2 = (int k) => k + 100;
        o[t] = Local(5) + lam(10) + lam2(1) + x;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 8 stackalloc in nested expressions (conditional, argument)
public static partial class NestedStackallocKernels
{
    [GpuDeviceFunction]
    public static int SumOf(ReadOnlySpan<int> s)
    {
        int r = 0;
        for (int n = 0; n < s.Length; n++)
        {
            r = r * 3 + s[n];
        }

        return r;
    }

    [GpuDeviceFunction]
    public static int DevConditional(int v)
    {
        Span<int> s = (v & 1) == 0 ? stackalloc int[2] { v, 1 } : stackalloc int[3] { 1, 2, v };
        return SumOf(s) + s.Length * 1000;
    }

    [GpuDeviceFunction]
    public static int DevArgument(int v)
    {
        return SumOf(stackalloc int[3] { v, 1, 2 }) + SumOf(stackalloc int[2] { 2, v });
    }

    [GpuKernel]
    public static void ConditionalKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        Span<int> s = (v & 1) == 0 ? stackalloc int[2] { v, 1 } : stackalloc int[3] { 1, 2, v };
        o[t] = SumOf(s) + s.Length * 1000;
    }

    [GpuKernel]
    public static void ArgumentKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        o[t] = SumOf(stackalloc int[3] { v, 1, 2 }) + SumOf(stackalloc int[2] { 2, v });
    }

    [GpuKernel]
    public static void ConditionalDeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevConditional(i[t]);
    }

    [GpuKernel]
    public static void ArgumentDeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevArgument(i[t]);
    }
}
